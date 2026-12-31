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

Loader::~Loader() {
  Stop();
  {
    std::unique_lock lock(mutex_);
    idle_.wait(lock, [this] { return reading_ == 0u && !working_; });
  }
  if (thread_.joinable()) {
    thread_.join();
  }
}

void Loader::ClearLocked() {
  for (const auto& [hash, kept] : kept_) {
    numbers_.unused_files += kept.used ? 0u : 1u;
  }
  kept_.clear();
  order_.clear();
  unlike_.clear();
  being_read_.clear();
  numbers_.kept = 0;
}

void Loader::Resume() {
  // The mount before may still be read from: those reads end first and what they bring is dropped.
  Stop();
  const std::scoped_lock lock(mutex_);
  answering_ = true;
  stopping_ = false;  // a thread that did not come back in time goes on for the new mount
}

void Loader::Stop() {
  bool answered = false;
  bool ended = false;
  {
    std::unique_lock lock(mutex_);
    answered = std::exchange(answering_, false);
    stopping_ = true;
    ahead_.clear();
    ahead_bytes_ = 0;
    wake_.notify_all();
    ended = idle_.wait_for(lock, limits_.stop_wait, [this] { return reading_ == 0u && !working_; });
    ++mount_;  // what a read that did not end in time brings later is not kept
    ClearLocked();
  }
  if (!ended && answered) {
    log_(true, std::format("[loader] a read has not ended after {} ms and is left alone",
                           limits_.stop_wait.count()));
  }
  if (answered) {
    Report(true);
  }
}

void Loader::StartThreadLocked() {
  if (working_) {
    return;
  }
  if (thread_.joinable()) {
    thread_.join();  // it has let go of the lock for the last time
  }
  thread_ = std::thread([this] { Work(); });
  working_ = true;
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

// The caller has counted itself in reading_, and for a whole file put the hash in being_read_.
Loader::Bytes Loader::Read(uint32_t hash, const std::string& path, uint32_t offset, uint32_t size,
                           uint32_t whole, uint32_t mount, bool ahead) {
  const bool range = size != whole;
  auto bytes = std::make_shared<std::vector<uint8_t>>(size);
  uint32_t length = 0;
  const bool came = source_.read(path, offset, bytes->data(), size, length);
  const bool alike = came && length == whole;
  bool tell = false;
  Bytes result;
  {
    const std::scoped_lock lock(mutex_);
    if (!range && mount == mount_) {
      being_read_.erase(hash);
    }
    ++(range ? numbers_.ranges_read : numbers_.files_read);
    (range ? numbers_.ranges_bytes : numbers_.files_bytes) += alike ? size : 0u;
    if (alike) {
      result = bytes;
      if (!range && answering_ && mount == mount_) {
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
                                  path, hash, whole, length)
                    : std::format("[loader] {} (0x{:08X}): Godot's mount refused it, left to the game", path,
                                  hash));
  }
  // Last, as Stop may let the source go once this is down.
  const std::scoped_lock lock(mutex_);
  DoneLocked();
  return result;
}

Loader::Range Loader::Find(uint32_t hash, uint32_t offset, uint32_t size, uint32_t whole,
                           uint64_t held_limit) {
  uint32_t mount = 0;
  {
    const std::scoped_lock lock(mutex_);
    if (!answering_) {
      return {};
    }
    if (size == 0u || uint64_t{offset} + size > whole || whole > limits_.file_bytes) {
      ++numbers_.bad_range;
      return {};
    }
    if (unlike_.contains(hash)) {
      ++numbers_.unlike;
      return {};
    }
    ++reading_;
    mount = mount_;
  }

  const auto leave = [this](uint64_t& why) -> Range {
    const std::scoped_lock lock(mutex_);
    ++why;
    DoneLocked();
    return {};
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
  bool all = false;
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
    } else if (whole <= limits_.at_once_bytes && !being_read_.contains(hash)) {
      being_read_.insert(hash);
      all = true;
    } else {
      why = size > limits_.at_once_bytes ? &numbers_.late : nullptr;
      // Only when more of the file is to come.
      if (uint64_t{offset} + size < whole && !stopping_ && mount == mount_ && !being_read_.contains(hash) &&
          ahead_bytes_ + whole <= limits_.waiting_bytes) {
        being_read_.insert(hash);
        ahead_.push_back(Ahead{hash, whole, path});
        ahead_bytes_ += whole;
        fetch = true;
        StartThreadLocked();
      }
    }
  }
  if (fetch) {
    wake_.notify_one();
  }
  if (why != nullptr) {
    return leave(*why);
  }
  if (kept != nullptr) {
    const std::scoped_lock lock(mutex_);
    DoneLocked();
    return {std::move(kept), offset};
  }
  return all ? Range{Read(hash, path, 0u, whole, whole, mount, false), offset}
             : Range{Read(hash, path, offset, size, whole, mount, false), 0u};
}

Loader::Range Loader::Take(uint32_t hash, uint32_t offset, uint32_t size, uint32_t whole,
                           uint64_t held_limit) {
  const auto since = Clock::now();
  Range range = Find(hash, offset, size, whole, held_limit);
  const auto now = Clock::now();
  const auto took =
      static_cast<uint64_t>(std::chrono::duration_cast<std::chrono::nanoseconds>(now - since).count());
  bool report = false;
  {
    const std::scoped_lock lock(mutex_);
    if (range.bytes != nullptr) {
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
  return range;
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
    uint32_t mount = 0;
    {
      std::unique_lock lock(mutex_);
      wake_.wait(lock, [this] { return stopping_ || !ahead_.empty(); });
      if (stopping_) {
        working_ = false;
        idle_.notify_all();
        return;
      }
      mount = mount_;
      next = std::move(ahead_.front());
      ahead_.pop_front();
      ahead_bytes_ -= next.whole;
      ++reading_;
    }
    Read(next.hash, next.path, 0u, next.whole, next.whole, mount, true);
  }
}

void Loader::Report(bool last) {
  const LoaderNumbers n = Numbers();
  log_(false,
       std::format("[loader] {}: gave {} reads ({:.1f} MB, {} from files kept), Godot read {} files ({:.1f} "
                   "MB, {} for nothing) and {} ranges ({:.1f} MB); left to the game: {} late, {} over its limit, {} "
                   "of another kind, {} not mounted, {} overridden, {} of a download, {} unlike, {} ranges; the game holds {:.1f} "
                   "MB (most {:.1f}), kept here {:.1f} MB (most {:.1f}); opens took {:.1f} ms, longest {:.2f} ms",
                   last ? "at the end" : "so far", n.given, Mb(n.given_bytes), n.given_kept, n.files_read,
                   Mb(n.files_bytes), n.unused_files, n.ranges_read, Mb(n.ranges_bytes), n.late, n.full,
                   n.other_kind, n.not_mounted,
                   n.overridden, n.download, n.unlike, n.bad_range, Mb(n.held), Mb(n.held_most), Mb(n.kept),
                   Mb(n.kept_most), Ms(n.open_ns), Ms(n.open_longest_ns)));
}

}  // namespace refii::vfs
