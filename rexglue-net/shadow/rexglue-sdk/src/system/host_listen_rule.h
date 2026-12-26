// refii — WHEN A GAME'S LISTENING PORT IS OPEN ON THIS MACHINE (xsocket.cpp XSocket::Listen).
//
// A title's listen() on a TCP socket became a listen() on a host socket bound to every address of
// the machine, whatever the settings said: Fable II's shows as TCP 25002 and Fable III's as 25003
// to 25005 in a socket listing with RexNet off. XSocket::Listen is the only place the game process
// makes a listening socket for other machines (the debug channel is Godot's own, on 127.0.0.1).
//
// In Fable II the title has two callers of listen(). Havok's hkBsdSocket::listen (TU1 0x82D62BA8)
// serves the Havok visual debugger: every physics world made (TU1 0x8260F300) starts one on the
// next port of a counter that begins at 25001 (TU1 0x83320BA4), so the first world's is 25002. The
// other is Lionhead's LHDSM server thread (TU1 0x82C78B38, port 3311), not seen listening in a run.
// Fable III's three ports were seen in the listing only; its binary was not read for them.
//
// THE RULE is the owner's and has one input: these ports are open when `rexnet = true` and closed
// when `rexnet = false`. With RexNet off the host socket is never put into the listening state, the
// title's listen() fails, and it closes the socket as it does when the port is taken.
//
// A UDP socket has no listen(): it takes packets from the moment it is bound. With RexNet off
// XSocket::Bind therefore binds it on 127.0.0.1, where no other machine reaches it, and the title's
// bind() succeeds as before. Linux refuses Fable II's ports (1000 to 1003, below 1024) either way.

#ifndef REFII_SHADOW_SYSTEM_HOST_LISTEN_RULE_H
#define REFII_SHADOW_SYSTEM_HOST_LISTEN_RULE_H

#include <cstdint>

namespace rex::system {

/// Whether a title's listening port is opened on the host: exactly the `rexnet` setting.
constexpr bool HostListenOpen(bool rexnet_setting) { return rexnet_setting; }

/// The address a title's UDP socket is bound on, in host byte order: the title's own while the rule
/// has its ports open, 127.0.0.1 while they are closed.
constexpr uint32_t HostUdpBindAddress(bool rexnet_setting, uint32_t title_address) {
  return HostListenOpen(rexnet_setting) ? title_address : 0x7F000001u;
}

/// The title's listen(): `host_listen` (the host's listen(), 0 when it worked) runs only while the
/// rule has the port open. Whether the title's listen() succeeded.
template <typename HostListen>
bool ListenOnHost(bool rexnet_setting, HostListen&& host_listen) {
  return HostListenOpen(rexnet_setting) && host_listen() == 0;
}

}  // namespace rex::system

#endif  // REFII_SHADOW_SYSTEM_HOST_LISTEN_RULE_H
