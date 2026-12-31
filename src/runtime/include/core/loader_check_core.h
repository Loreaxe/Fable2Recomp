// The loader check's rules without the guest and without Godot: both are handed in, so
// tools/tests/loader_check_test.cpp runs them alone. See core/loader_check.h for what it is for.

#pragma once

#include <chrono>
#include <condition_variable>
#include <cstdint>
#include <deque>
#include <functional>
#include <map>
#include <memory>
#include <mutex>
#include <string>
#include <thread>
#include <unordered_map>
#include <vector>

namespace refii::vfs {

/// What is asked of Godot's mount. Called on the check's own thread only.
struct LoaderCheckSource {
  std::function<std::string(uint32_t hash)> name;            // empty: not in the mount
  std::function<bool(const std::string& path)> is_override;  // a mod's or a composed file
  std::function<bool(const std::string& path, uint32_t& size)> size;
  /// The first `count` bytes into `out`; how many came in `written`.
  std::function<bool(const std::string& path, uint8_t* out, uint32_t count, uint32_t& written)> read;
};

struct LoaderCheckNumbers {
  uint64_t opened = 0;            // by hash
  uint64_t opened_unqueued = 0;   // of those, answered without the guest's queue
  uint64_t opened_bytes = 0;      // asked for by a stated size
  uint64_t submitted_by_hash = 0;
  uint64_t submitted_other = 0;   // the queue's other work: by name, from an open file, saves
  uint64_t waits = 0;             // for a request opened by hash
  uint64_t waits_other = 0;
  uint64_t waits_long = 0;        // 100 ms and more, both kinds
  uint64_t wait_ns = 0;
  uint64_t wait_longest_ns = 0;

  uint64_t same = 0;
  uint64_t same_bytes = 0;
  uint64_t different = 0;
  uint64_t too_short = 0;    // the range does not fit in Godot's file
  uint64_t not_mounted = 0;  // Godot knows no file for the hash
  uint64_t overridden = 0;   // a mod's file, meant to differ
  uint64_t unreadable = 0;   // Godot refused, or the range is past the limit
  uint64_t dropped = 0;      // the copies waiting for the thread were at their limit
  uint64_t unread = 0;       // opened again at the same address before anyone took the bytes

  uint64_t cost_calls = 0;   // what the check took on the guest's threads
  uint64_t cost_ns = 0;
  uint64_t cost_longest_ns = 0;
};

class LoaderCheck {
 public:
  struct Limits {
    size_t waiting_bytes = 64u * 1024u * 1024u;       // copies not compared yet
    uint32_t whole_file_bytes = 32u * 1024u * 1024u;  // up to here Godot's file is read whole
    uint32_t range_end = 256u * 1024u * 1024u;        // no range that ends past this is compared
    uint32_t reported = 20u;                          // differences written out one by one
    std::chrono::milliseconds report_every{10000};
    std::chrono::milliseconds stop_wait{2000};        // the longest Stop waits for the read that runs
  };
  using Log = std::function<void(bool warning, const std::string& line)>;

  static constexpr uint32_t kToTheEnd = 0xFFFFFFFFu;

  LoaderCheck(bool compare, LoaderCheckSource source, Log log, Limits limits);
  ~LoaderCheck();
  LoaderCheck(const LoaderCheck&) = delete;
  LoaderCheck& operator=(const LoaderCheck&) = delete;

  /// Godot answers from here on.
  void Resume();
  /// Drops what waits and ends the thread. A read that takes longer than Limits::stop_wait is left alone:
  /// the thread ends after what it compares.
  void Stop();

  void Opened(uint32_t request, uint32_t hash, uint32_t offset, uint32_t size, uint32_t caller,
              bool queued);
  void Created(uint32_t request);
  void Submitted(bool by_hash);
  void Waited(uint32_t request, uint64_t nanoseconds);
  bool WantsBytes(uint32_t request);
  void Bytes(uint32_t request, const void* bytes, uint32_t size);

  LoaderCheckNumbers Numbers();
  /// Waits until every copy is compared; for the test.
  void Drain();

 private:
  struct Open {
    uint32_t hash;
    uint32_t offset;
    uint32_t size;
    bool taken;
  };
  struct Buffer {
    std::unique_ptr<uint8_t[]> bytes;
    size_t capacity = 0;
  };
  struct Copy {
    uint32_t hash;
    uint32_t offset;
    uint32_t size;
    bool to_the_end;
    Buffer buffer;
  };
  class Cost;

  void Work();
  void Compare(const Copy& copy);
  void Differs(const Copy& copy, const std::string& path, const std::string& how, uint64_t& count);
  void Report(bool last);
  void StartThreadLocked();

  const bool compare_;
  const LoaderCheckSource source_;
  const Log log_;
  const Limits limits_;

  std::mutex mutex_;
  std::condition_variable wake_;
  std::condition_variable idle_;
  std::thread thread_;
  bool answering_ = false;
  bool stopping_ = false;
  bool busy_ = false;
  bool working_ = false;  // the thread has not come to its end
  bool changed_ = false;
  std::unordered_map<uint32_t, Open> opens_;
  std::map<uint32_t, uint64_t> callers_;
  std::deque<Copy> copies_;
  size_t copies_bytes_ = 0;
  std::vector<Buffer> spare_;
  LoaderCheckNumbers numbers_;

  // The thread's own: the last file it read, as a header and its data are often asked for in turn.
  uint32_t file_hash_ = 0;
  std::string file_path_;
  std::vector<uint8_t> file_;
  uint32_t reported_ = 0;
};

}  // namespace refii::vfs
