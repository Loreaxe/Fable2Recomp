// The loader's rules without the guest and without Godot: both are handed in, so
// tools/tests/loader_test.cpp runs them alone. See core/loader.h for what it is for.
//
// A file is kept whole, as Godot's mount gives it, in the PC's memory up to a limit; the least recently
// used goes first. An open is answered at once when the file is there, or small enough to be read by
// the thread that asks; of a larger file that thread reads the range alone, when that is small enough.
// Otherwise the game reads the range itself, as it always did. When more of a larger file is still to
// come a thread of the loader's fetches it, so that the next open finds it. Nobody ever waits here for
// another thread's read.

#pragma once

#include <chrono>
#include <condition_variable>
#include <cstdint>
#include <deque>
#include <functional>
#include <list>
#include <memory>
#include <mutex>
#include <string>
#include <thread>
#include <unordered_map>
#include <unordered_set>
#include <vector>

namespace refii::vfs {

/// What is asked of Godot's mount, from any thread.
struct LoaderSource {
  std::function<std::string(uint32_t hash)> name;            // empty: not in the mount
  std::function<bool(const std::string& path)> is_override;  // a mod's, a composed or a loose file
  std::function<bool(const std::string& path)> is_download;  // of a download, or in the place of one's
  /// The file's length in `whole`, and `count` bytes from `offset` on when it is long enough for them.
  std::function<bool(const std::string& path, uint32_t offset, uint8_t* out, uint32_t count, uint32_t& whole)>
      read;
};

struct LoaderKinds {
  bool models = false;
  bool textures = false;
  bool Any() const { return models || textures; }
  bool Holds(const std::string& path) const;
};

struct LoaderNumbers {
  uint64_t given = 0;
  uint64_t given_bytes = 0;
  uint64_t given_kept = 0;     // of those, from a file that was there already
  uint64_t files_read = 0;     // whole, by Godot, on either kind of thread
  uint64_t files_bytes = 0;
  uint64_t ranges_read = 0;    // ranges of larger files
  uint64_t ranges_bytes = 0;

  // Left to the game, by reason.
  uint64_t late = 0;           // not there yet and too large to read at once
  uint64_t full = 0;           // the game holds more than its limit
  uint64_t other_kind = 0;
  uint64_t not_mounted = 0;
  uint64_t overridden = 0;
  uint64_t download = 0;
  uint64_t unlike = 0;         // Godot's file has another length, or was refused
  uint64_t bad_range = 0;

  uint64_t unused_files = 0;   // fetched ahead and dropped without an open answered from them
  uint64_t held = 0;           // bytes the game holds now, and the most it ever held
  uint64_t held_most = 0;
  uint64_t kept = 0;           // bytes kept here now, and the most
  uint64_t kept_most = 0;
  uint64_t open_ns = 0;        // what the opens took on the game's threads, given or not
  uint64_t open_longest_ns = 0;
};

class Loader {
 public:
  using Bytes = std::shared_ptr<const std::vector<uint8_t>>;
  /// What was asked for starts at `at` in `bytes`: a whole file, or that range alone. Null: the game's.
  struct Range {
    Bytes bytes;
    uint32_t at = 0;
  };
  using Log = std::function<void(bool warning, const std::string& line)>;

  struct Limits {
    uint64_t kept_bytes = 64u * 1024u * 1024u;    // files kept in the PC's memory
    uint32_t file_bytes = 32u * 1024u * 1024u;    // a larger file is always the game's
    uint32_t at_once_bytes = 512u * 1024u;        // a file or range the thread that opens it may read
    uint64_t waiting_bytes = 32u * 1024u * 1024u; // files asked for ahead and not read yet
    uint32_t reported = 20u;                      // files of another length, written out one by one
    std::chrono::milliseconds report_every{10000};
    std::chrono::milliseconds stop_wait{2000};    // the longest Stop waits for the reads that run
  };

  Loader(LoaderKinds kinds, LoaderSource source, Log log, Limits limits);
  ~Loader();
  Loader(const Loader&) = delete;
  Loader& operator=(const Loader&) = delete;

  /// Godot answers from here on, with a mount that may be another one: nothing is kept from before.
  void Resume();
  /// Starts no read any more, drops what waits, and gives the reads that run Limits::stop_wait to end. One
  /// that takes longer is left alone: what it brings is not kept, and the source must bear it until then.
  void Stop();

  /// Null bytes when the game is to read the range itself.
  Range Take(uint32_t hash, uint32_t offset, uint32_t size, uint32_t whole, uint64_t held_limit);
  void Given(uint32_t file, uint32_t size);
  void Released(uint32_t file);

  LoaderNumbers Numbers();
  /// Waits until nothing is left to fetch; for the test.
  void Drain();

 private:
  struct Kept {
    Bytes bytes;
    std::list<uint32_t>::iterator place;
    bool used;
  };
  struct Ahead {
    uint32_t hash;
    uint32_t whole;
    std::string path;
  };

  Range Find(uint32_t hash, uint32_t offset, uint32_t size, uint32_t whole, uint64_t held_limit);
  Bytes Read(uint32_t hash, const std::string& path, uint32_t offset, uint32_t size, uint32_t whole,
             uint32_t mount, bool ahead);
  Bytes KeptLocked(uint32_t hash);
  void KeepLocked(uint32_t hash, const Bytes& bytes, bool used);
  void ClearLocked();
  void DoneLocked();
  void StartThreadLocked();
  void Work();
  void Report(bool last);

  const LoaderKinds kinds_;
  const LoaderSource source_;
  const Log log_;
  const Limits limits_;

  std::mutex mutex_;
  std::condition_variable wake_;
  std::condition_variable idle_;
  std::thread thread_;
  bool answering_ = false;
  bool stopping_ = false;  // from Stop to Resume
  bool working_ = false;   // the thread has not come to its end
  uint32_t reading_ = 0;  // threads that are asking Godot
  uint32_t mount_ = 0;    // counts the mounts
  uint32_t reported_ = 0;
  std::chrono::steady_clock::time_point next_report_{};
  std::unordered_map<uint32_t, Kept> kept_;
  std::list<uint32_t> order_;                  // the most recently used first
  std::unordered_set<uint32_t> being_read_;    // and what waits to be
  std::unordered_set<uint32_t> unlike_;        // not asked for again
  std::deque<Ahead> ahead_;
  uint64_t ahead_bytes_ = 0;
  std::unordered_map<uint32_t, uint32_t> files_;  // the guest's memory files, with their bytes
  LoaderNumbers numbers_;
};

}  // namespace refii::vfs
