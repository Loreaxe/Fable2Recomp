// OUR OWN TRAFFIC BETWEEN TWO CO-OP MACHINES, over RexNet beside the title's: the co-op channel, short
// messages on port 0xEF11, and the mod sync stream, bytes in order on port 0xEF12. The guest's packets
// are untouched, and no guest socket sees ours. Both numbers are what players' games speak today.
//
// The functions below exist in every build; without RexNet each answers that there is nobody.
#pragma once

#include <cstdint>

namespace refii::coop {

/// Our value in a player's presence: their achievements (RefiiNetSetPlayerAchievements).
inline constexpr uint16_t kRichKeyPlayerAchievements = 0xFF04;

/// Has our ports taken, and the profile's name written, each time RexNet starts. Called before the
/// title is launched.
void InstallTransport();

/// Whether a datagram for the guest port `port` comes from the co-op partner. Fable II's presence, port
/// 1002, comes from everyone in the shard.
constexpr bool NamesThePartner(uint16_t port) { return port != 1002; }

}  // namespace refii::coop

extern "C" {

uint16_t RefiiCoopChannelPort(void);
/// The partner's virtual address, or 0 before the first session packet and after they left.
uint32_t RefiiCoopChannelPeer(void);
void RefiiCoopChannelForget(void);
/// Takes the oldest message, NUL-terminated. Its byte count, or 0 when none waits.
uint32_t RefiiCoopChannelTake(char* out, uint32_t capacity);

/// Opens the stream to the partner. 0 when RexNet is down or no partner is known.
int RefiiSyncChannelConnect(void);
/// 0 idle, 1 connecting, 2 open, 3 closed by the peer, 4 connect failed, 5 inbox overflowed.
int RefiiSyncChannelState(void);
int RefiiSyncChannelSend(const uint8_t* data, uint32_t len);
uint32_t RefiiSyncChannelReceive(uint8_t* out, uint32_t capacity);
void RefiiSyncChannelClose(void);

}  // extern "C"
