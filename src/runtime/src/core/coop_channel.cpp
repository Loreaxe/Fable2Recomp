// refii — REFII'S CO-OP CHANNEL IS TOLD WHEN ITS PEER LEAVES. The channel
// (core/coop_transport.h) learns its peer from the first inbound game datagram and keeps it; the
// title states the end of that peer in its session calls, XSessionLeaveRemote on the host and
// XSessionLeaveLocal on the console that left (the payload's xsession_leave_hooks.cpp). Here, in
// refii_runtime, because the channel's state lives in the runtime the payload links.

#include "core/coop_transport.h"
#include "core/payload_bridge.h"

extern "C" void refii_bridge_coop_channel_forget(void) { RefiiCoopChannelForget(); }
