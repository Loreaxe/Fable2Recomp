using System.Collections.Generic;
using System.Text;
using GdUnit4;
using Refii.Core;
using static GdUnit4.Assertions;

namespace Refii.Tests.Launcher;

/// <summary>When Steam's virtual controller is let in, and which controllers are then used.</summary>
[TestSuite]
public class SteamDeckPadTests
{
	private static readonly Dictionary<int, (int, int)> Ids = new()
	{
		[0] = (0x28de, 0x11ff), // Steam's virtual controller
		[1] = (0x28de, 0x1205), // the Deck's own
		[2] = (0x045e, 0x0b13), // somebody's Xbox controller
		[3] = (0x28de, 0x11ff),
		[4] = (0, 0), // one that says nothing about itself
	};

	private static int[] Used(params int[] connected) => Engine_SteamDeckPad.WithoutTwins(connected, id => Ids[id]);

	[TestCase]
	public void Board_IsBothDecks_AndNothingElse()
	{
		AssertThat(Engine_SteamDeckPad.IsDeckBoard("Valve", "Jupiter")).IsTrue();
		AssertThat(Engine_SteamDeckPad.IsDeckBoard("Valve", "Galileo")).IsTrue();
		AssertThat(Engine_SteamDeckPad.IsDeckBoard("Valve", "Other")).IsFalse();
		AssertThat(Engine_SteamDeckPad.IsDeckBoard("ASUSTeK COMPUTER INC.", "Galileo")).IsFalse();
	}

	[TestCase]
	public void Variable_IsNeverChangedOnceSet()
	{
		AssertThat(Engine_SteamDeckPad.Wants(true, null)).IsTrue();
		AssertThat(Engine_SteamDeckPad.Wants(true, "1")).IsFalse();
		AssertThat(Engine_SteamDeckPad.Wants(true, "0")).IsFalse();
		AssertThat(Engine_SteamDeckPad.Wants(true, string.Empty)).IsFalse();
		AssertThat(Engine_SteamDeckPad.Wants(false, null)).IsFalse();
	}

	[TestCase]
	public void VirtualPad_IsReadFromTheKernelsList()
	{
		AssertThat(Engine_SteamDeckPad.ListsVirtualPad(
			"I: Bus=0003 Vendor=28de Product=11ff Version=0001\nN: Name=\"Microsoft X-Box 360 pad 0\"\n")).IsTrue();
		AssertThat(Engine_SteamDeckPad.ListsVirtualPad(
			"I: Bus=0003 Vendor=28de Product=1205 Version=0110\nN: Name=\"28de:11ff\"\n")).IsFalse();
		AssertThat(Engine_SteamDeckPad.ListsVirtualPad(string.Empty)).IsFalse();
	}

	[TestCase]
	public void NoControllerIsUsedTwice()
	{
		AssertThat(Used(0)).ContainsExactly(0);
		AssertThat(Used(1)).ContainsExactly(1);
		AssertThat(Used(0, 1)).ContainsExactly(0);
		AssertThat(Used(0, 2)).ContainsExactly(2);
		AssertThat(Used(0, 2, 3)).ContainsExactly(2);
		AssertThat(Used(0, 3)).ContainsExactly(0, 3);
		AssertThat(Used(0, 4)).ContainsExactly(0, 4);
		AssertThat(Used()).IsEmpty();
	}

	[TestCase]
	public void CommandLine_KeepsEveryArgument()
	{
		List<byte[]> arguments = Engine_SteamDeckRestart.SplitCommandLine(
			Encoding.UTF8.GetBytes("./Fable Return to Albion.x86_64\0--fullscreen\0\0--path\0/home/déck/a b\0"));
		AssertThat(arguments.Count).IsEqual(5);
		AssertThat(Encoding.UTF8.GetString(arguments[0])).IsEqual("./Fable Return to Albion.x86_64");
		AssertThat(arguments[2].Length).IsEqual(0);
		AssertThat(Encoding.UTF8.GetString(arguments[4])).IsEqual("/home/déck/a b");
	}
}
