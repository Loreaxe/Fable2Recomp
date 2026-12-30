namespace Refii.Tests;

using System;
using System.IO;
using System.Linq;
using GdUnit4;
using static GdUnit4.Assertions;

/// <summary>
/// The game's ports follow one setting: open to other machines while <c>rexnet.enabled</c> is on,
/// closed while it is off. The host locks the SDK's <c>net.open_ports</c> to it before the title starts
/// (src/runtime/src/core/locked_settings.cpp), and the SDK's guest sockets ask that setting before they
/// bind, listen, connect or send. The debug channel is Godot's own and stays on 127.0.0.1.
/// These tests read the sources. The rule is run by src/runtime/tests/p0_runtime_test.cpp (the lock)
/// and by the SDK's tests/unit/kernel/net_test.cpp (real sockets, both states).
/// </summary>
[TestSuite]
public sealed class HostListenRuleTests
{
    private const string Lock = "src/runtime/src/core/locked_settings.cpp";
    private const string App = "src/host/refii_app.h";
    private const string SdkSource = "rexglue-net/rexglue-sdk/src";
    private const string Sockets = SdkSource + "/xam/socket_object.cpp";

    /// <summary>The body of a top level C++ function, from the text it starts with to its closing brace.</summary>
    private static string Body(string file, string start)
    {
        string source = RepoSourceHelper.ReadRepoFile(file);
        int from = source.IndexOf("\n" + start, StringComparison.Ordinal);
        AssertThat(from).OverrideFailureMessage($"{file}: '{start}' is not defined").IsGreaterEqual(0);
        int to = source.IndexOf("\n}\n", from, StringComparison.Ordinal);
        AssertThat(to).OverrideFailureMessage($"{file}: '{start}' has no end").IsGreater(from);
        return source.Substring(from, to - from);
    }

    private static void Has(string text, string part, string otherwise) =>
        AssertThat(text.Contains(part, StringComparison.Ordinal)).OverrideFailureMessage(otherwise).IsTrue();

    /// <summary>The first text stands in the source, and before the second.</summary>
    private static void Before(string text, string first, string second, string otherwise)
    {
        int at = text.IndexOf(first, StringComparison.Ordinal);
        AssertThat(at).OverrideFailureMessage(otherwise).IsGreaterEqual(0);
        AssertThat(text.IndexOf(second, StringComparison.Ordinal)).OverrideFailureMessage(otherwise).IsGreater(at);
    }

    /// <summary>A checkout without the SDK submodule has nothing to read.</summary>
    private static bool HasSdkSource() =>
        Directory.Exists(Path.Combine(RepoSourceHelper.RepoRoot, SdkSource.Replace('/', Path.DirectorySeparatorChar)));

    [TestCase]
    public void TheRule_HasOneInput_TheRexNetSetting()
    {
        string source = RepoSourceHelper.ReadRepoFile(Lock);
        Has(source, "kOnline = \"rexnet.enabled\";", "the rule no longer reads rexnet.enabled");
        Has(source, "kOpenPorts = \"net.open_ports\";", "the rule no longer sets net.open_ports");

        string body = Body(Lock, "rex::Result<void> LockPortsToRexNet(");
        Has(body, "online.has_value() ? (*online)->GetText() : std::string(\"false\");",
            "the ports are no longer the RexNet setting alone, closed in a build without RexNet");
        Has(body, "return settings.SetText(SettingLayer::kLock, kOpenPorts, open);",
            "net.open_ports is not locked, so another setting could open the ports");
        AssertThat(body.Split("settings.Find(").Length - 1)
            .OverrideFailureMessage("the rule reads a second setting").IsEqual(1);
    }

    [TestCase]
    public void TheHost_LocksThePorts_BeforeTheTitleStarts()
    {
        string source = RepoSourceHelper.ReadRepoFile(App);
        Before(source, "= Init(", "refii::settings::LockPortsToRexNet(REX_SETTINGS())",
            "the ports are locked before the settings are read");
        Before(source, "refii::settings::LockPortsToRexNet(REX_SETTINGS())", "= LaunchTitle()",
            "the title starts before its ports are locked");
    }

    [TestCase]
    public void TheTitlesSockets_AskTheRule()
    {
        if (!HasSdkSource())
        {
            return;
        }

        Has(Body(Sockets, "bool ArePortsOpen() {"), "GetXAMSettings().open_ports;",
            "the guest sockets do not read net.open_ports");
        Has(RepoSourceHelper.ReadRepoFile(SdkSource + "/xam/net_settings.h"), "REX_SETTING(bool, open_ports, false,",
            "net.open_ports is no longer closed by default");
        Before(Body(Sockets, "kernel::X_STATUS SocketObject::Bind("),
            "if (!ArePortsOpen() && !IsLoopback(host)) {", "socket.Bind(", "Bind goes past the rule");
        Before(Body(Sockets, "kernel::X_STATUS SocketObject::Listen("),
            "!ArePortsOpen() && !KeepListenerLocal(*this)", "socket.Listen(", "Listen goes past the rule");
        Before(Body(Sockets, "kernel::X_STATUS SocketObject::Connect("),
            "if (!IsWithinReach(host)) {", "socket.Connect(", "Connect goes past the rule");
        Before(Body(Sockets, "int SocketObject::SendTo("),
            "!IsWithinReach(nto)", "socket.SendTo(", "SendTo goes past the rule");
    }

    [TestCase]
    public void NothingElseInTheSdk_ListensForTheTitle()
    {
        if (!HasSdkSource())
        {
            return;
        }

        string root = Path.Combine(RepoSourceHelper.RepoRoot, SdkSource.Replace('/', Path.DirectorySeparatorChar));
        string[] files = Directory.EnumerateFiles(root, "*.cpp", SearchOption.AllDirectories)
            .Where(file => File.ReadAllText(file).Contains("socket.Listen(", StringComparison.Ordinal))
            .Select(file => Path.GetRelativePath(root, file).Replace('\\', '/'))
            .ToArray();
        AssertThat(string.Join(", ", files)).IsEqual("xam/socket_object.cpp");

        // The host's own listen() has one caller for each platform, the socket class under it.
        string[] raw = Directory.EnumerateFiles(root, "*.cpp", SearchOption.AllDirectories)
            .Where(file => File.ReadAllText(file).Contains(" listen(", StringComparison.Ordinal))
            .Select(file => Path.GetRelativePath(root, file).Replace('\\', '/'))
            .OrderBy(file => file, StringComparer.Ordinal)
            .ToArray();
        AssertThat(string.Join(", ", raw)).IsEqual("base/socket_posix.cpp, base/socket_win.cpp");
    }

    /// <summary>The player has one switch, RexNet on or off. These two are not offered beside it.</summary>
    [TestCase]
    public void NoMenu_OffersThePortsOrTheTestSetting()
    {
        string root = Path.Combine(RepoSourceHelper.RepoRoot, "Godot", "src");
        foreach (string file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
        {
            string text = File.ReadAllText(file);
            foreach (string name in new[] { "net.open_ports", "rexnet.loopback_only" })
            {
                AssertThat(text.Contains($"\"{name}\"", StringComparison.Ordinal))
                    .OverrideFailureMessage($"{file} offers {name}").IsFalse();
            }
        }
    }

    [TestCase]
    public void TheDebugChannel_ListensOnThisMachineOnly()
    {
        string server = RepoSourceHelper.ReadGodotFile("src/game/GameDebugServer.cs");
        AssertThat(server.Contains("_server.Listen((ushort)port, \"127.0.0.1\")", StringComparison.Ordinal)).IsTrue();
        AssertThat(server.Contains("_server.Listen((ushort)port)", StringComparison.Ordinal)).IsFalse();
    }
}
