namespace Refii.Tests;

using System;
using System.IO;
using GdUnit4;
using static GdUnit4.Assertions;

/// <summary>
/// The game's listening ports follow one setting: open when <c>rexnet = true</c>, closed when
/// <c>rexnet = false</c> (rexglue-net/shadow/rexglue-sdk/src/system/host_listen_rule.h). The title's
/// listen() is the only place the game process makes a listening socket for other machines, so it
/// goes through the rule and nothing else calls the host's listen(). The debug channel is Godot's
/// own and stays on 127.0.0.1. The rule is run against real sockets, both states, by
/// tools/tests/host_listen_rule_test.cpp.
/// </summary>
[TestSuite]
public sealed class HostListenRuleTests
{
    private const string Socket = "rexglue-net/shadow/rexglue-sdk/src/system/xsocket.cpp";
    private const string Rule = "rexglue-net/shadow/rexglue-sdk/src/system/host_listen_rule.h";

    private static string ListenBody()
    {
        string source = RepoSourceHelper.ReadRepoFile(Socket);
        int from = source.IndexOf("\nX_STATUS XSocket::Listen(int backlog) {", StringComparison.Ordinal);
        AssertThat(from).OverrideFailureMessage("XSocket::Listen is not defined").IsGreaterEqual(0);
        int to = source.IndexOf("\n}\n", from, StringComparison.Ordinal);
        return source.Substring(from, to - from);
    }

    [TestCase]
    public void TheRule_HasOneInput_TheRexNetSetting()
    {
        string rule = RepoSourceHelper.ReadRepoFile(Rule);
        AssertThat(rule.Contains(
            "constexpr bool HostListenOpen(bool rexnet_setting) { return rexnet_setting; }", StringComparison.Ordinal))
            .OverrideFailureMessage("the rule is no longer the rexnet setting alone").IsTrue();
        AssertThat(rule.Contains("return HostListenOpen(rexnet_setting) && host_listen() == 0;", StringComparison.Ordinal))
            .OverrideFailureMessage("the host's listen() no longer waits for the rule").IsTrue();
    }

    [TestCase]
    public void TheTitlesListen_AsksTheRuleWithTheSetting()
    {
        string body = ListenBody();
        AssertThat(body.Contains("rexnet_setting = REXCVAR_GET(rexnet);", StringComparison.Ordinal))
            .OverrideFailureMessage("XSocket::Listen does not read the rexnet setting").IsTrue();
        AssertThat(body.Contains("bool rexnet_setting = false;", StringComparison.Ordinal))
            .OverrideFailureMessage("a build without RexNet must keep the port closed").IsTrue();
        AssertThat(body.Contains(
            "if (!ListenOnHost(rexnet_setting, [&] { return listen(native_handle_, backlog); })) {\n    return X_STATUS_UNSUCCESSFUL;",
            StringComparison.Ordinal))
            .OverrideFailureMessage("XSocket::Listen does not put the host's listen() behind the rule").IsTrue();
    }

    [TestCase]
    public void TheTitlesUdpBind_AsksTheRuleWithTheSetting()
    {
        string source = RepoSourceHelper.ReadRepoFile(Socket);
        int from = source.IndexOf("\nX_STATUS XSocket::Bind(", StringComparison.Ordinal);
        AssertThat(from).OverrideFailureMessage("XSocket::Bind is not defined").IsGreaterEqual(0);
        string body = source.Substring(from, source.IndexOf("\n}\n", from, StringComparison.Ordinal) - from);
        AssertThat(body.Contains("rexnet_setting = REXCVAR_GET(rexnet);", StringComparison.Ordinal))
            .OverrideFailureMessage("XSocket::Bind does not read the rexnet setting").IsTrue();
        AssertThat(body.Contains(
            "host_name.sin_addr = HostUdpBindAddress(rexnet_setting, name->sin_addr);", StringComparison.Ordinal))
            .OverrideFailureMessage("a UDP socket is no longer bound where the rule says").IsTrue();
        AssertThat(body.Contains("bind(native_handle_, (sockaddr*)name, name_len)", StringComparison.Ordinal))
            .OverrideFailureMessage("XSocket::Bind binds the title's own address past the rule").IsFalse();
    }

    [TestCase]
    public void NothingElseInTheShadowTree_ListensOnTheHost()
    {
        string root = Path.Combine(RepoSourceHelper.RepoRoot, "rexglue-net", "shadow", "rexglue-sdk", "src");
        int calls = 0;
        foreach (string file in Directory.EnumerateFiles(root, "*.cpp", SearchOption.AllDirectories))
        {
            string text = File.ReadAllText(file);
            for (int at = text.IndexOf(" listen(", StringComparison.Ordinal); at >= 0;
                 at = text.IndexOf(" listen(", at + 1, StringComparison.Ordinal))
            {
                calls++;
                AssertThat(file.Replace('\\', '/').EndsWith("/src/system/xsocket.cpp", StringComparison.Ordinal))
                    .OverrideFailureMessage($"{file} calls the host's listen() outside the rule").IsTrue();
            }
        }

        AssertThat(calls).OverrideFailureMessage("host listen() calls in the shadow tree").IsEqual(1);
    }

    [TestCase]
    public void TheDebugChannel_ListensOnThisMachineOnly()
    {
        string server = RepoSourceHelper.ReadGodotFile("src/game/GameDebugServer.cs");
        AssertThat(server.Contains("_server.Listen((ushort)port, \"127.0.0.1\")", StringComparison.Ordinal)).IsTrue();
        AssertThat(server.Contains("_server.Listen((ushort)port)", StringComparison.Ordinal)).IsFalse();
    }
}
