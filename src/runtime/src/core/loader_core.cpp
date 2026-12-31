#include "core/loader_core.h"

#include <algorithm>
#include <cctype>
#include <format>
#include <string_view>
#include <utility>

namespace refii::vfs {
namespace {

using Clock = std::chrono::steady_clock;

double Ms(uint64_t nanoseconds) { return static_cast<double>(nanoseconds) / 1e6; }
double Mb(uint64_t bytes) { return static_cast<double>(bytes) / (1024.0 * 1024.0); }

bool EndsWith(std::string_view path, std::string_view ending) {
  return path.size() >= ending.size() &&
         std::ranges::equal(path.substr(path.size() - ending.size()), ending, [](char a, char b) {
           return std::tolower(static_cast<unsigned char>(a)) == b;
         });
}

}  // namespace

bool LoaderKinds::Holds(const std::string& path) const {
  // A .gmd is a model's own table of bones and sockets, beside it in the same bank.
  return (models && (EndsWith(path, ".mdl") || EndsWith(path, ".gmd"))) || (textures && EndsWith(path, ".tex"));
}

Loader::Loader(LoaderKinds kinds, LoaderSource source, Log log, Limits limits)
    : kinds_(kinds), source_(std::move(source)), log_(std::move(log)), limits_(limits) {}

Loader::~Loader() { Stop(); }

void Loader::ClearLocked() {
  for (const auto& [hash, kept] : kept_) {
    numbers_.unused_files += kept.used ? 0u : 1u;
  }
  kept_.clear();
  order_.clear();
  unlike_.clear();
  numbers_.kept = 0;
}

void Loader::Resume() {
  // The mount before may still be read from: those reads end first and what they bring is dropped.
  Stop();
  const std::scoped_lock lock(mutex_);
  answering_ = true;
}

void Loader::Stop() {
  std::thread thread;
  bool answered = false;
  {
    const std::scoped_lock lock(mutex_);
    answered = std::exchange(answering_, false);
    stopping_ = true;
    for (const Ahead& ahead : ahead_) {
      being_read_.erase(ahead.hash);
    }
    ahead_.clear();
    ahead_bytes_ = 0;
    thread = std::move(thread_);
  }
  wake_.notify_all();
  if (thread.joinable()) {
    thread.join();
  }
  {
    std::unique_lock lock(mutex_);
    idle_.wait_for(lock, limits_.stop_wait, [this] { return reading_ == 0u; });
    ++mount_;  // what a thread that did not come back in time brings later is not kept
    ClearLocked();
    stopping_ = false;
  }
  if (answered) {
    Report(true);
  }
}

void Loader::DoneLocked() {
  --reading_;
  idle_.notify_all();
}

Loader::Bytes Loader::KeptLocked(uint32_t hash) {
  const auto found = kept_.find(hash);
  if (found == kept_.end()) {
    return nullptr;
  }
  found->second.used = true;
  order_.splice(order_.begin(), order_, found->second.place);
  return found->second.bytes;
}

void Loader::KeepLocked(uint32_t hash, const Bytes& bytes, bool used) {
  if (kept_.contains(hash) || bytes->size() > limits_.kept_bytes) {
    return;
  }
  while (!order_.empty() && numbers_.kept + bytes->size() > limits_.kept_bytes) {
    const auto oldest = kept_.find(order_.back());
    numbers_.kept -= oldest->second.bytes->size();
    numbers_.unused_files += oldest->second.used ? 0u : 1u;
    kept_.erase(oldest);
    order_.pop_back();
  }
  order_.push_front(hash);
  kept_.emplace(hash, Kept{bytes, order_.begin(), used});
  numbers_.kept += bytes->size();
  numbers_.kept_most = std::max(numbers_.kept_most, numbers_.kept);
}

// The caller has counted itself in reading_ and put the hash in being_read_.
Loader::Bytes Loader::Read(uint32_t hash, const std::string& path, uint32_t whole, bool ahead) {
  auto file = std::make_shared<std::vector<uint8_t>>();
  uint32_t mount = 0;
  {
    const std::scoped_lock lock(mutex_);
    mount = mount_;
  }
  const bool came = source_.read(path, *file);
  const bool alike = came && file->size() == whole;
  bool tell = false;
  Bytes result;
  {
    const std::scoped_lock lock(mutex_);
    being_read_.erase(hash);
    ++numbers_.files_read;
    numbers_.files_bytes += file->size();
    if (alike) {
      result = file;
      if (answering_ && mount == mount_) {
        KeepLocked(hash, result, !ahead);
      }
    } else if (mount == mount_) {
      unlike_.insert(hash);
      numbers_.unlike += ahead ? 0u : 1u;
      tell = reported_ < limits_.reported;
      reported_ += tell ? 1u : 0u;
    }
  }
  if (tell) {
    log_(true, came ? std::format("[loader] {} (0x{:08X}) has {} bytes in the game and {} in Godot's mount: "
                                  "left to the game",
                                  path, hash, whole, file->size())
                    : std::format("[loader] {} (0x{:08X}): Godot's mount refused it, left to the game", path,
                                  hash));
  }
  // Last, as Stop may let the source go once this is down.
  const std::scoped_lock lock(mutex_);
  DoneLocked();
  return result;
}

Loader::Bytes Loader::Find(uint32_t hash, uint32_t offset, uint32_t size, uint32_t whole,
                           uint64_t held_limit) {
  {
    const std::scoped_lock lock(mutex_);
    if (!answering_) {
      return nullptr;
    }
    if (size == 0u || uint64_t{offset} + size > whole || whole > limits_.file_bytes) {
      ++numbers_.bad_range;
      return nullptr;
    }
    if (unlike_.contains(hash)) {
      ++numbers_.unlike;
      return nullptr;
    }
    ++reading_;
  }

  const auto leave = [this](uint64_t& why) -> Bytes {
    const std::scoped_lock lock(mutex_);
    ++why;
    DoneLocked();
    return nullptr;
  };

  // Asked at every open, before what is kept: a mod may take a file's place at any time.
  const std::string path = source_.name(hash);
  if (path.empty()) {
    return leave(numbers_.not_mounted);
  }
  if (!kinds_.Holds(path)) {
    return leave(numbers_.other_kind);
  }
  if (source_.is_override(path)) {
    return leave(numbers_.overridden);
  }
  if (source_.is_download(path)) {
    return leave(numbers_.download);
  }

  Bytes kept;
  uint64_t* why = nullptr;
  bool fetch = false;
  {
    const std::scoped_lock lock(mutex_);
    kept = KeptLocked(hash);
    if (kept != nullptr && kept->size() != whole) {
      kept = nullptr;
      why = &numbers_.unlike;
    } else if (numbers_.held + size > held_limit) {
      kept = nullptr;
      why = &numbers_.full;
    } else if (kept != nullptr) {
      ++numbers_.given_kept;
    } else if (being_read_.contains(hash)) {
      why = &numbers_.late;
    } else if (whole <= limits_.at_once_bytes) {
      being_read_.insert(hash);
    } else {
      why = &numbers_.late;
      // Only when more of the file is to come: the range asked for now is read by the game.
      if (uint64_t{offset} + size < whole && !stopping_ && ahead_bytes_ + whole <= limits_.waiting_bytes) {
        being_read_.insert(hash);
        ahead_.push_back(Ahead{hash, whole, path});
        ahead_bytes_ += whole;
        fetch = true;
        if (!thread_.joinable()) {
          thread_ = std::thread([this] { Work(); });
        }
      }
    }
  }
  if (why != nullptr) {
    if (fetch) {
      wake_.notify_one();
    }
    return leave(*why);
  }
  if (kept != nullptr) {
    const std::scoped_lock lock(mutex_);
    DoneLocked();
    return kept;
  }
  return Read(hash, path, whole, false);
}

Loader::Bytes Loader::Take(uint32_t hash, uint32_t offset, uint32_t size, uint32_t whole,
                           uint64_t held_limit) {
  const auto since = Clock::now();
  Bytes bytes = Find(hash, offset, size, whole, held_limit);
  const auto now = Clock::now();
  const auto took =
      static_cast<uint64_t>(std::chrono::duration_cast<std::chrono::nanoseconds>(now - since).count());
  bool report = false;
  {
    const std::scoped_lock lock(mutex_);
    if (bytes != nullptr) {
      ++numbers_.given;
      numbers_.given_bytes += size;
    }
    numbers_.open_ns += took;
    numbers_.open_longest_ns = std::max(numbers_.open_longest_ns, took);
    if (answering_ && now >= next_report_) {
      report = next_report_ != Clock::time_point{};
      next_report_ = now + limits_.report_every;
    }
  }
  if (report) {
    Report(false);
  }
  return bytes;
}

void Loader::Given(uint32_t file, uint32_t size) {
  const std::scoped_lock lock(mutex_);
  uint32_t& held = files_[file];
  numbers_.held += size;
  numbers_.held -= held;
  held = size;
  numbers_.held_most = std::max(numbers_.held_most, numbers_.held);
}

void Loader::Released(uint32_t file) {
  const std::scoped_lock lock(mutex_);
  const auto found = files_.find(file);
  if (found != files_.end()) {
    numbers_.held -= found->second;
    files_.erase(found);
  }
}

LoaderNumbers Loader::Numbers() {
  const std::scoped_lock lock(mutex_);
  return numbers_;
}

void Loader::Drain() {
  std::unique_lock lock(mutex_);
  idle_.wait(lock, [this] { return ahead_.empty() && reading_ == 0u; });
}

void Loader::Work() {
  for (;;) {
    Ahead next;
    {
      std::unique_lock lock(mutex_);
      wake_.wait(lock, [this] { return stopping_ || !ahead_.empty(); });
      if (stopping_) {
        return;
      }
      next = std::move(ahead_.front());
      ahead_.pop_front();
      ahead_bytes_ -= next.whole;
      ++reading_;
    }
    Read(next.hash, next.path, next.whole, true);
  }
}

void Loader::Report(bool last) {
  const LoaderNumbers n = Numbers();
  log_(false,
       std::format("[loader] {}: gave {} reads ({:.1f} MB, {} from files kept), Godot read {} files ({:.1f} "
                   "MB, {} for nothing); left to the game: {} late, {} over its limit, {} of another kind, {} "
                   "not mounted, {} overridden, {} of a download, {} unlike, {} ranges; the game holds {:.1f} "
                   "MB (most {:.1f}), kept here {:.1f} MB (most {:.1f}); opens took {:.1f} ms, longest {:.2f} ms",
                   last ? "at the end" : "so far", n.given, Mb(n.given_bytes), n.given_kept, n.files_read,
                   Mb(n.files_bytes), n.unused_files, n.late, n.full, n.other_kind, n.not_mounted,
                   n.overridden, n.download, n.unlike, n.bad_range, Mb(n.held), Mb(n.held_most), Mb(n.kept),
                   Mb(n.kept_most), Ms(n.open_ns), Ms(n.open_longest_ns)));
}

}  // namespace refii::vfs
