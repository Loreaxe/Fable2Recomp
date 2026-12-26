// When a game's listening port is open on this machine
// (rexglue-net/shadow/rexglue-sdk/src/system/host_listen_rule.h): open while `rexnet = true`, closed
// while `rexnet = false`, and nothing else decides it. Run against real sockets on 127.0.0.1: with the
// setting off the host socket never listens and a connection to its port is refused; with it on the
// connection is taken.
// Build: c++ -std=c++20 -I rexglue-net/shadow/rexglue-sdk/src/system tools/tests/host_listen_rule_test.cpp && ./a.out

#include <cassert>
#include <cerrno>
#include <cstdint>
#include <cstdio>
#include <initializer_list>

#include <arpa/inet.h>
#include <netinet/in.h>
#include <sys/socket.h>
#include <unistd.h>

#include "host_listen_rule.h"

using rex::system::HostListenOpen;
using rex::system::HostUdpBindAddress;
using rex::system::ListenOnHost;

namespace {

// A TCP socket bound as the title binds its own, here on 127.0.0.1 with a port the host picks.
int BoundSocket(uint16_t* port) {
  const int fd = socket(AF_INET, SOCK_STREAM, 0);
  assert(fd >= 0);
  sockaddr_in name{};
  name.sin_family = AF_INET;
  name.sin_addr.s_addr = htonl(INADDR_LOOPBACK);
  name.sin_port = 0;
  assert(bind(fd, reinterpret_cast<sockaddr*>(&name), sizeof(name)) == 0);
  socklen_t length = sizeof(name);
  assert(getsockname(fd, reinterpret_cast<sockaddr*>(&name), &length) == 0);
  *port = ntohs(name.sin_port);
  return fd;
}

// 0 when a connection to 127.0.0.1:port is taken, else the errno.
int ConnectTo(uint16_t port) {
  const int fd = socket(AF_INET, SOCK_STREAM, 0);
  assert(fd >= 0);
  sockaddr_in name{};
  name.sin_family = AF_INET;
  name.sin_addr.s_addr = htonl(INADDR_LOOPBACK);
  name.sin_port = htons(port);
  const int result = connect(fd, reinterpret_cast<sockaddr*>(&name), sizeof(name)) == 0 ? 0 : errno;
  close(fd);
  return result;
}

// Whether the kernel has the socket in the listening state.
bool IsListening(int fd) {
  int listening = 0;
  socklen_t length = sizeof(listening);
  assert(getsockopt(fd, SOL_SOCKET, SO_ACCEPTCONN, &listening, &length) == 0);
  return listening != 0;
}

}  // namespace

int main() {
  // The rule has one input.
  static_assert(HostListenOpen(true));
  static_assert(!HostListenOpen(false));

  // rexnet = false: the host's listen() is never called, the title's listen() fails, the port is closed.
  {
    uint16_t port = 0;
    const int fd = BoundSocket(&port);
    int host_calls = 0;
    const bool listened = ListenOnHost(false, [&] {
      ++host_calls;
      return listen(fd, 2);
    });
    assert(!listened);
    assert(host_calls == 0);
    assert(!IsListening(fd));
    assert(ConnectTo(port) == ECONNREFUSED);
    close(fd);
  }

  // rexnet = true: the host listens and a connection is taken.
  {
    uint16_t port = 0;
    const int fd = BoundSocket(&port);
    int host_calls = 0;
    const bool listened = ListenOnHost(true, [&] {
      ++host_calls;
      return listen(fd, 2);
    });
    assert(listened);
    assert(host_calls == 1);
    assert(IsListening(fd));
    assert(ConnectTo(port) == 0);
    close(fd);
  }

  // rexnet = true and the host refuses (the port is taken): the title's listen() fails as before.
  assert(!ListenOnHost(true, [] { return -1; }));

  // UDP: every address becomes 127.0.0.1 with the setting off and stays the title's with it on.
  for (const bool rexnet : {false, true}) {
    const int fd = socket(AF_INET, SOCK_DGRAM, 0);
    assert(fd >= 0);
    sockaddr_in name{};
    name.sin_family = AF_INET;
    name.sin_addr.s_addr = htonl(HostUdpBindAddress(rexnet, INADDR_ANY));
    assert(bind(fd, reinterpret_cast<sockaddr*>(&name), sizeof(name)) == 0);
    socklen_t length = sizeof(name);
    assert(getsockname(fd, reinterpret_cast<sockaddr*>(&name), &length) == 0);
    assert(ntohl(name.sin_addr.s_addr) == (rexnet ? INADDR_ANY : INADDR_LOOPBACK));
    close(fd);
  }

  std::puts("host_listen_rule_test: ok");
  return 0;
}
