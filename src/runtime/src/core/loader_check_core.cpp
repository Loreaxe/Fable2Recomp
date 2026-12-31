#include "core/loader_check_core.h"

#include <algorithm>
#include <cstring>
#include <format>
#include <utility>

namespace refii::vfs {
namespace {

using Clock = std::chrono::steady_clock;

constexpr uint64_t kLongWaitNs = 100'000'000u;
constexpr size_t kSpareBuffers = 8u;
constexpr size_t kCallersShown = 8u;

double Ms(uint64_t nanoseconds) { return static_cast<double>(nanoseconds) / 1e6; }
double Mb(uint64_t bytes) { return static_cast<double>(bytes) / (1024.0 * 1024.0); }

}  // namespace

// What one call took from the guest's thread, the wait for the lock included.
class LoaderCheck::Cost {
 public:
  explicit Cost(LoaderCheck& check) : check_(check), since_(Clock::now()) {}
  ~Cost() {
    const std::scoped_lock lock(check_.mutex_);
    const auto took = static_cast<uint64_t>(
        std::chrono::duration_cast<std::chrono::nanoseconds>(Clock::now() - since_).count());
    ++check_.numbers_.cost_calls;
    check_.numbers_.cost_ns += took;
    check_.numbers_.cost_longest_ns = std::max(check_.numbers_.cost_longest_ns, took);
  }

 private:
  LoaderCheck& check_;
  const Clock::time_point since_;
};

LoaderCheck::LoaderCheck(bool compare, LoaderCheckSource source, Log log, Limits limits)
    : compare_(compare), source_(std::move(source)), log_(std::move(log)), limits_(limits) {}

LoaderCheck::~LoaderCheck() {
  Stop();
  if (thread_.joinable()) {
    thread_.join();
  }
}

void LoaderCheck::Resume() {
  const std::scoped_lock lock(mutex_);
  answering_ = true;
  stopping_ = false;
}

void LoaderCheck::Stop() {
  bool ran = false;
  {
    std::unique_lock lock(mutex_);
    ran = answering_ && working_;
    answering_ = false;
    stopping_ = true;
    numbers_.dropped += copies_.size();
    copies_.clear();
    copies_bytes_ = 0;
    wake_.notify_all();
    idle_.wait_for(lock, limits_.stop_wait, [this] { return !working_; });
  }
  if (ran) {
    Report(true);
  }
}

void LoaderCheck::StartThreadLocked() {
  changed_ = true;
  if (answering_ && !stopping_ && !working_) {
    if (thread_.joinable()) {
      thread_.join();  // it has let go of the lock for the last time
    }
    thread_ = std::thread([this] { Work(); });
    working_ = true;
  }
}

void LoaderCheck::Opened(uint32_t request, uint32_t hash, uint32_t offset, uint32_t size,
                         uint32_t caller, bool queued) {
  const Cost cost(*this);
  const std::scoped_lock lock(mutex_);
  ++numbers_.opened;
  numbers_.opened_unqueued += queued ? 0u : 1u;
  numbers_.opened_bytes += size != kToTheEnd ? size : 0u;
  ++callers_[caller];
  if (request != 0u) {
    opens_[request] = Open{hash, offset, size, false};
  }
  StartThreadLocked();
}

void LoaderCheck::Created(uint32_t request) {
  const Cost cost(*this);
  const std::scoped_lock lock(mutex_);
  const auto open = opens_.find(request);
  if (open == opens_.end()) {
    return;
  }
  numbers_.unread += open->second.taken ? 0u : 1u;
  opens_.erase(open);
}

void LoaderCheck::Submitted(bool by_hash) {
  const std::scoped_lock lock(mutex_);
  ++(by_hash ? numbers_.submitted_by_hash : numbers_.submitted_other);
  StartThreadLocked();
}

void LoaderCheck::Waited(uint32_t request, uint64_t nanoseconds) {
  const std::scoped_lock lock(mutex_);
  ++(opens_.contains(request) ? numbers_.waits : numbers_.waits_other);
  numbers_.waits_long += nanoseconds >= kLongWaitNs ? 1u : 0u;
  numbers_.wait_ns += nanoseconds;
  numbers_.wait_longest_ns = std::max(numbers_.wait_longest_ns, nanoseconds);
  changed_ = true;
}

bool LoaderCheck::WantsBytes(uint32_t request) {
  if (!compare_) {
    return false;
  }
  const std::scoped_lock lock(mutex_);
  const auto open = opens_.find(request);
  return answering_ && open != opens_.end() && !open->second.taken;
}

void LoaderCheck::Bytes(uint32_t request, const void* bytes, uint32_t size) {
  if (!compare_ || bytes == nullptr) {
    return;
  }
  const Cost cost(*this);
  Copy copy{};
  {
    const std::scoped_lock lock(mutex_);
    const auto open = opens_.find(request);
    if (!answering_ || open == opens_.end() || open->second.taken) {
      return;
    }
    open->second.taken = true;
    // The guest's buffer may be longer than what was asked for: a read in whole disc sectors.
    copy.to_the_end = open->second.size == kToTheEnd;
    copy.size = copy.to_the_end ? size : std::min(size, open->second.size);
    copy.hash = open->second.hash;
    copy.offset = open->second.offset;
    if (copies_bytes_ + copy.size > limits_.waiting_bytes) {
      ++numbers_.dropped;
      return;
    }
    copies_bytes_ += copy.size;
    // A buffer used before costs no fresh pages; the smallest that fits.
    auto best = spare_.end();
    for (auto spare = spare_.begin(); spare != spare_.end(); ++spare) {
      if (spare->capacity >= copy.size && (best == spare_.end() || spare->capacity < best->capacity)) {
        best = spare;
      }
    }
    if (best != spare_.end()) {
      copy.buffer = std::move(*best);
      spare_.erase(best);
    }
  }
  if (copy.buffer.capacity < copy.size) {
    copy.buffer.bytes = std::make_unique_for_overwrite<uint8_t[]>(copy.size);
    copy.buffer.capacity = copy.size;
  }
  if (copy.size != 0u) {
    std::memcpy(copy.buffer.bytes.get(), bytes, copy.size);
  }
  {
    const std::scoped_lock lock(mutex_);
    if (!answering_) {
      copies_bytes_ -= std::min<size_t>(copies_bytes_, copy.size);
      ++numbers_.dropped;
      return;
    }
    copies_.push_back(std::move(copy));
    StartThreadLocked();
  }
  wake_.notify_one();
}

LoaderCheckNumbers LoaderCheck::Numbers() {
  const std::scoped_lock lock(mutex_);
  return numbers_;
}

void LoaderCheck::Drain() {
  std::unique_lock lock(mutex_);
  idle_.wait(lock, [this] { return copies_.empty() && !busy_; });
}

void LoaderCheck::Work() {
  auto next_report = Clock::now() + limits_.report_every;
  for (;;) {
    Copy copy{};
    bool have = false;
    {
      std::unique_lock lock(mutex_);
      wake_.wait_until(lock, next_report, [this] { return stopping_ || !copies_.empty(); });
      if (stopping_) {
        working_ = false;
        idle_.notify_all();
        return;
      }
      if (!copies_.empty()) {
        copy = std::move(copies_.front());
        copies_.pop_front();
        busy_ = have = true;
      }
    }
    if (have) {
      Compare(copy);
      const std::scoped_lock lock(mutex_);
      copies_bytes_ -= std::min<size_t>(copies_bytes_, copy.size);
      if (spare_.size() < kSpareBuffers) {
        spare_.push_back(std::move(copy.buffer));
      }
      busy_ = false;
      idle_.notify_all();
    }
    if (Clock::now() >= next_report) {
      Report(false);
      next_report = Clock::now() + limits_.report_every;
    }
  }
}

void LoaderCheck::Compare(const Copy& copy) {
  const auto count = [this](uint64_t& number) {
    const std::scoped_lock lock(mutex_);
    ++number;
  };

  if (file_hash_ != copy.hash) {
    file_path_ = source_.name(copy.hash);
    file_hash_ = copy.hash;
    file_.clear();
  }
  if (file_path_.empty()) {
    count(numbers_.not_mounted);
    return;
  }
  if (source_.is_override(file_path_)) {
    count(numbers_.overridden);
    return;
  }

  uint32_t file_size = 0;
  const uint64_t end = uint64_t{copy.offset} + copy.size;
  if (!source_.size(file_path_, file_size)) {
    count(numbers_.unreadable);
    return;
  }
  if (end > file_size) {
    Differs(copy, file_path_, std::format("Godot's file has {} bytes", file_size), numbers_.too_short);
    return;
  }
  if (copy.to_the_end && end != file_size) {
    Differs(copy, file_path_, std::format("read to the end, but Godot's file has {} bytes", file_size),
            numbers_.different);
    return;
  }
  if (end > limits_.range_end) {
    count(numbers_.unreadable);
    return;
  }

  if (file_.size() < end) {
    const uint32_t wanted =
        file_size <= limits_.whole_file_bytes ? file_size : static_cast<uint32_t>(end);
    uint32_t written = 0;
    file_.resize(wanted);
    if (!source_.read(file_path_, file_.data(), wanted, written) || written != wanted) {
      file_.clear();
      count(numbers_.unreadable);
      return;
    }
  }

  const uint8_t* const own = copy.buffer.bytes.get();
  const uint8_t* const godot = file_.data() + copy.offset;
  if (copy.size == 0u || std::memcmp(own, godot, copy.size) == 0) {
    const std::scoped_lock lock(mutex_);
    ++numbers_.same;
    numbers_.same_bytes += copy.size;
    return;
  }
  const auto first = static_cast<uint32_t>(std::mismatch(own, own + copy.size, godot).first - own);
  uint64_t unlike = 0;
  for (uint32_t i = first; i < copy.size; ++i) {
    unlike += own[i] != godot[i] ? 1u : 0u;
  }
  Differs(copy, file_path_,
          std::format("{} bytes unlike, the first at +0x{:X}: the game 0x{:02X}, Godot 0x{:02X}", unlike,
                      first, own[first], godot[first]),
          numbers_.different);
}

void LoaderCheck::Differs(const Copy& copy, const std::string& path, const std::string& how,
                          uint64_t& count) {
  {
    const std::scoped_lock lock(mutex_);
    ++count;
  }
  if (reported_ < limits_.reported) {
    ++reported_;
    log_(true, std::format("[loader-check] DIFFERENT {} (0x{:08X}) offset {} size {}: {}", path, copy.hash,
                           copy.offset, copy.size, how));
  }
}

void LoaderCheck::Report(bool last) {
  LoaderCheckNumbers n;
  std::vector<std::pair<uint32_t, uint64_t>> callers;
  {
    const std::scoped_lock lock(mutex_);
    if (!changed_ && !last) {
      return;
    }
    changed_ = false;
    n = numbers_;
    callers.assign(callers_.begin(), callers_.end());
  }
  std::ranges::stable_sort(callers, std::ranges::greater{}, &std::pair<uint32_t, uint64_t>::second);
  std::string who;
  for (size_t i = 0; i < callers.size() && i < kCallersShown; ++i) {
    who += std::format(" 0x{:08X}={}", callers[i].first, callers[i].second);
  }
  const char* const kind = last ? "at the end" : "so far";
  log_(false, std::format("[loader-check] {}: {} opens by hash ({:.1f} MB, {} without the queue), queue got "
                          "{} by hash and {} others; waited {} + {} times, {:.0f} ms in all, longest {:.0f} "
                          "ms, {} of 100 ms or more; callers{}",
                          kind, n.opened, Mb(n.opened_bytes), n.opened_unqueued, n.submitted_by_hash,
                          n.submitted_other, n.waits, n.waits_other, Ms(n.wait_ns), Ms(n.wait_longest_ns),
                          n.waits_long, who));
  if (compare_) {
    log_(false,
         std::format("[loader-check] {}: {} reads the same ({:.1f} MB), {} different, {} longer than Godot's "
                     "file; not compared: {} not mounted, {} overridden, {} unreadable, {} dropped, {} never "
                     "taken",
                     kind, n.same, Mb(n.same_bytes), n.different, n.too_short, n.not_mounted, n.overridden,
                     n.unreadable, n.dropped, n.unread));
  }
  log_(false, std::format("[loader-check] {}: cost on the game's threads {:.1f} ms in {} calls, longest "
                          "{:.2f} ms",
                          kind, Ms(n.cost_ns), n.cost_calls, Ms(n.cost_longest_ns)));
}

}  // namespace refii::vfs
