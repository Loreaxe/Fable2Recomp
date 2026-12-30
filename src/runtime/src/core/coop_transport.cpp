#include "core/coop_transport.h"

#include <algorithm>
#include <atomic>
#include <cstddef>
#include <cstring>
#include <deque>
#include <fstream>
#include <ios>
#include <mutex>
#include <string>
#include <utility>

#include "core/rex_log.h"

#ifdef REXGLUE_ENABLE_REXNET
#include <rex/net/rexnet.h>
#include <rex/string/text.h>
#endif

namespace {

constexpr uint16_t kCoopPort = 0xEF11;
constexpr std::size_t kCoopInboxMax = 32;
std::mutex g_coop_mutex;
std::deque<std::string> g_coop_inbox;
/// Never guessed: every datagram for the guest names its source, so the partner is whoever sent the
/// title session traffic last.
std::atomic<uint32_t> g_coop_peer{0};

/// One stream at a time.
constexpr std::size_t kSyncInboxMax = 8u * 1024u * 1024u;
enum SyncState : int { kIdle, kConnecting, kOpen, kClosedByPeer, kConnectFailed, kOverflowed };
std::mutex g_sync_mutex;
uint64_t g_sync_stream = 0;
int g_sync_state = kIdle;
std::string g_sync_inbox;

#ifdef REXGLUE_ENABLE_REXNET
constexpr uint16_t kSyncPort = 0xEF12;

void TakeCoopMessage(uint32_t peer, const uint8_t* data, uint32_t len) {
  static std::atomic<uint32_t> seen{0};
  const uint32_t n = seen.fetch_add(1, std::memory_order_relaxed) + 1;
  if ((n & (n - 1)) == 0) {
    REXLOG_INFO("Refii co-op channel: inbound #{} from 10.77.{}.{} ({} bytes)", n, (peer >> 8) & 0xFF,
                peer & 0xFF, len);
  }
  const std::lock_guard lock(g_coop_mutex);
  if (g_coop_inbox.size() >= kCoopInboxMax) {
    g_coop_inbox.pop_front();
  }
  g_coop_inbox.emplace_back(reinterpret_cast<const char*>(data), len);
}

/// Whoever sends the title game traffic is the co-op partner, and that address is where our own channel
/// answers. Not from the presence port: a third player in the shard would become the partner and lose it
/// again twice a second, and half of the host's hero records went to them.
void LearnPartner(uint32_t peer, uint16_t port) {
  if (refii::coop::NamesThePartner(port) &&
      g_coop_peer.exchange(peer, std::memory_order_relaxed) != peer) {
    REXLOG_INFO("Refii co-op channel: peer is 10.77.{}.{} (learned from game traffic on port {})",
                (peer >> 8) & 0xFF, peer & 0xFF, port);
  }
}

bool AcceptSync(uint64_t stream, uint32_t peer) {
  const std::lock_guard lock(g_sync_mutex);
  if (g_sync_stream != 0 || g_sync_state == kConnecting) {
    REXLOG_INFO("Refii mod sync: a second stream from 10.77.{}.{} refused, one is up",
                (peer >> 8) & 0xFF, peer & 0xFF);
    return false;
  }
  g_sync_stream = stream;
  g_sync_state = kOpen;
  g_sync_inbox.clear();
  REXLOG_INFO("Refii mod sync: stream {} accepted from 10.77.{}.{}", stream, (peer >> 8) & 0xFF,
              peer & 0xFF);
  return true;
}

void FinishSyncConnect(uint32_t peer, uint64_t stream) {
  {
    const std::lock_guard lock(g_sync_mutex);
    if (g_sync_state == kConnecting) {
      g_sync_stream = stream;
      g_sync_state = stream != 0 ? kOpen : kConnectFailed;
      REXLOG_INFO("Refii mod sync: connect to 10.77.{}.{} {}", (peer >> 8) & 0xFF, peer & 0xFF,
                  stream != 0 ? "established" : "failed");
      return;
    }
  }
  // Closed from our side while connecting: not left open on the peer's machine.
  if (rex::net::RexNet* net = rex::net::RexNet::shared(); net != nullptr && stream != 0) {
    net->StreamClose(stream);
  }
}

void TakeSyncBytes(uint64_t stream, const uint8_t* data, uint32_t len) {
  const std::lock_guard lock(g_sync_mutex);
  if (stream == 0 || stream != g_sync_stream) {
    return;
  }
  if (g_sync_inbox.size() + len > kSyncInboxMax) {
    g_sync_state = kOverflowed;
  } else {
    g_sync_inbox.append(reinterpret_cast<const char*>(data), len);
  }
}

void EndSync(uint64_t stream) {
  const std::lock_guard lock(g_sync_mutex);
  if (stream != 0 && stream == g_sync_stream) {
    g_sync_state = kClosedByPeer;
    REXLOG_INFO("Refii mod sync: stream {} closed by the peer", stream);
  }
}

/// The name the guest signs in with, beside the key it is derived from: the host names the profile's
/// folder after it (Refii.Save.Engine_SaveProfiles).
void WriteProfileName(const rex::net::RexNet& net) {
  std::ofstream file(net.data_dir() / "profile_name.txt", std::ios::trunc);
  if (!file.good()) {
    REXLOG_WARN("Refii: the profile's name could not be written to {}", rex::string::PathToUTF8(net.data_dir()));
    return;
  }
  file << net.profile_name() << '\n';
}

void OnRexNetStart(rex::net::RexNet& net) {
  // What an earlier start of this process left behind belongs to nobody.
  RefiiCoopChannelForget();
  {
    const std::lock_guard lock(g_sync_mutex);
    g_sync_stream = 0;
    g_sync_state = kIdle;
    g_sync_inbox.clear();
  }
  net.ReserveMessagePort(kCoopPort, [](uint32_t peer, uint16_t, const uint8_t* data, uint32_t len) {
    TakeCoopMessage(peer, data, len);
  });
  net.ReserveStreamPort(
      kSyncPort,
      {.accept = [](uint64_t stream, uint32_t peer, uint16_t) { return AcceptSync(stream, peer); },
       .connect = &FinishSyncConnect,
       .data = &TakeSyncBytes,
       .close = &EndSync});
  net.SetDatagramObserver(
      [](uint32_t peer, uint16_t, uint16_t dst_port) { LearnPartner(peer, dst_port); });
  WriteProfileName(net);
}
#endif

}  // namespace

namespace refii::coop {

void InstallTransport() {
#ifdef REXGLUE_ENABLE_REXNET
  rex::net::RexNet::SetStartHandler(&OnRexNetStart);
#endif
}

}  // namespace refii::coop

extern "C" {

uint16_t RefiiCoopChannelPort(void) { return kCoopPort; }

uint32_t RefiiCoopChannelPeer(void) { return g_coop_peer.load(std::memory_order_relaxed); }

/// The partner has left the title's session: forget them, and drop what they queued.
///
/// The address is learned from inbound game traffic and nothing else ends it, so a host back at
/// Hosting kept restating to the departed joiner's address. Every datagram it opens marks a
/// game in progress for RexNet, which defers shard placement; a joiner restarted under that stream
/// never entered the shard, so its join found no session to arm. The next joiner's first session
/// packet teaches the address again.
void RefiiCoopChannelForget(void) {
  const uint32_t was = g_coop_peer.exchange(0, std::memory_order_relaxed);
  {
    const std::lock_guard lock(g_coop_mutex);
    g_coop_inbox.clear();
  }
  if (was != 0) {
    REXLOG_INFO("Refii co-op channel: peer 10.77.{}.{} forgotten (it left the session)",
                (was >> 8) & 0xFF, was & 0xFF);
  }
}

uint32_t RefiiCoopChannelTake(char* out, uint32_t capacity) {
  if (out == nullptr || capacity == 0) {
    return 0;
  }
  std::string message;
  {
    const std::lock_guard lock(g_coop_mutex);
    if (g_coop_inbox.empty()) {
      return 0;
    }
    message = std::move(g_coop_inbox.front());
    g_coop_inbox.pop_front();
  }
  const auto written =
      static_cast<uint32_t>(std::min<std::size_t>(message.size(), capacity - 1));
  if (written < message.size()) {
    static std::atomic_flag said = ATOMIC_FLAG_INIT;
    if (!said.test_and_set(std::memory_order_relaxed)) {
      REXLOG_INFO("Refii co-op channel: a {}-byte message was CUT to the caller's {}-byte buffer",
                  message.size(), capacity);
    }
  }
  std::memcpy(out, message.data(), written);
  out[written] = '\0';
  return written;
}

int RefiiSyncChannelConnect(void) {
#ifdef REXGLUE_ENABLE_REXNET
  rex::net::RexNet* net = rex::net::RexNet::shared();
  const uint32_t peer = RefiiCoopChannelPeer();
  if (net == nullptr || peer == 0) {
    return 0;
  }
  {
    const std::lock_guard lock(g_sync_mutex);
    if (g_sync_state == kConnecting || g_sync_state == kOpen) {
      return 1;
    }
    g_sync_stream = 0;
    g_sync_state = kConnecting;
    g_sync_inbox.clear();
  }
  net->StreamConnect(peer, kSyncPort, kSyncPort);
  return 1;
#else
  return 0;
#endif
}

int RefiiSyncChannelState(void) {
  const std::lock_guard lock(g_sync_mutex);
  return g_sync_state;
}

int RefiiSyncChannelSend(const uint8_t* data, uint32_t len) {
  if (data == nullptr || len == 0) {
    return 0;
  }
#ifdef REXGLUE_ENABLE_REXNET
  uint64_t stream = 0;
  {
    const std::lock_guard lock(g_sync_mutex);
    if (g_sync_state != kOpen) {
      return 0;
    }
    stream = g_sync_stream;
  }
  rex::net::RexNet* net = rex::net::RexNet::shared();
  if (net == nullptr || stream == 0) {
    return 0;
  }
  net->StreamSend(stream, data, len);
  return 1;
#else
  return 0;
#endif
}

uint32_t RefiiSyncChannelReceive(uint8_t* out, uint32_t capacity) {
  if (out == nullptr || capacity == 0) {
    return 0;
  }
  const std::lock_guard lock(g_sync_mutex);
  const auto taken = static_cast<uint32_t>(std::min<std::size_t>(g_sync_inbox.size(), capacity));
  if (taken != 0) {
    std::memcpy(out, g_sync_inbox.data(), taken);
    g_sync_inbox.erase(0, taken);
  }
  return taken;
}

void RefiiSyncChannelClose(void) {
  uint64_t stream = 0;
  {
    const std::lock_guard lock(g_sync_mutex);
    stream = g_sync_stream;
    g_sync_stream = 0;
    g_sync_state = kIdle;
    g_sync_inbox.clear();
  }
#ifdef REXGLUE_ENABLE_REXNET
  if (rex::net::RexNet* net = rex::net::RexNet::shared(); net != nullptr && stream != 0) {
    net->StreamClose(stream);
  }
#else
  (void)stream;
#endif
}

}  // extern "C"
