namespace Refii.Tests;

using System.Linq;
using GdUnit4;
using Refii.Core;
using static GdUnit4.Assertions;
using Step = Refii.Core.Engine_PhotoShutter.Step;

/// <summary>Photo mode's shutter while it waits for textures: nothing in the picture changes, and leaving takes no photo.</summary>
[TestSuite]
public class PhotoShutterTests
{
	private static string Values(Engine_PhotoMode mode) =>
		string.Join('|', Enumerable.Range(0, Engine_PhotoMode.Settings.Length).Select(i => mode[i])) + "|" + mode.Selected;

	private static void ChangeEverything(Engine_PhotoMode mode)
	{
		mode.Select(1);
		for (int i = 0; i < Engine_PhotoMode.Settings.Length; i++)
		{
			mode.Adjust(i, 1);
		}
	}

	[TestCase]
	public void NoSettingChangesFromThePressToThePhoto()
	{
		var mode = new Engine_PhotoMode();
		ChangeEverything(mode);
		string chosen = Values(mode);
		AssertThat(mode.Shutter.Press()).IsTrue();
		AssertThat(mode.Shutter.Next(settled: false, enhancing: false, 1)).IsEqual(Step.Wait);
		ChangeEverything(mode);
		mode.Reset(40);
		AssertThat(Values(mode)).IsEqual(chosen);
		AssertThat(mode.Shutter.Next(settled: true, enhancing: false, 2)).IsEqual(Step.Take);
		ChangeEverything(mode);
		AssertThat(Values(mode)).IsEqual(chosen); // the picture is being taken
		mode.Shutter.End();
		ChangeEverything(mode);
		AssertThat(Values(mode)).IsNotEqual(chosen);
	}

	[TestCase]
	public void LeavingEndsTheWaitWithoutAPhoto()
	{
		var shutter = new Engine_PhotoShutter();
		AssertThat(shutter.Cancel()).IsFalse(); // nothing waits: the exit button leaves photo mode
		AssertThat(shutter.Press()).IsTrue();
		AssertThat(shutter.Press()).IsFalse();
		AssertThat(shutter.Next(false, false, 0.5)).IsEqual(Step.Wait);
		AssertThat(shutter.Cancel()).IsTrue();
		AssertThat(shutter.Cancel()).IsFalse(); // pressed again, it leaves
		AssertThat(shutter.Next(true, false, 0.6)).IsEqual(Step.Cancelled); // though all is back now
		shutter.End();

		// The next photo is a new one, and one being taken is not taken back.
		AssertThat(shutter.Press()).IsTrue();
		AssertThat(shutter.Next(true, false, 0)).IsEqual(Step.Take);
		AssertThat(shutter.Cancel()).IsFalse();
	}

	[TestCase]
	public void TheWaitHasAnEnd()
	{
		var shutter = new Engine_PhotoShutter();
		shutter.Press();
		AssertThat(shutter.Next(false, false, 7.9)).IsEqual(Step.Wait);
		AssertThat(shutter.Next(false, false, 8)).IsEqual(Step.Take);
		shutter.End();

		// Three seconds for the enhanced versions, once the textures are back, and eight in all.
		shutter.Press();
		AssertThat(shutter.Next(false, false, 1)).IsEqual(Step.Wait);
		AssertThat(shutter.Next(true, true, 2)).IsEqual(Step.Wait);
		AssertThat(shutter.Next(true, true, 4.9)).IsEqual(Step.Wait);
		AssertThat(shutter.Next(true, true, 5)).IsEqual(Step.Take);
		shutter.End();
		shutter.Press();
		AssertThat(shutter.Next(true, true, 0)).IsEqual(Step.Wait);
		AssertThat(shutter.Next(true, false, 0.3)).IsEqual(Step.Take);
		shutter.End();
		shutter.Press();
		AssertThat(shutter.Next(true, false, 0)).IsEqual(Step.Take); // everywhere else: at once
	}
}
