using Godot;

namespace Refii.Core;

/// <summary>
/// What the engine this game runs on can do, by its own project settings. The desktop game runs on our
/// Godot, whose releases differ, and the phone's on the official one.
/// </summary>
public static class Engine_EngineSettings
{
	/// <summary>
	/// Whether the running engine has this setting itself. <c>ProjectSettings.HasSetting</c> does not
	/// answer that: it is also true for a name that only project.godot states. A setting of the engine's
	/// own has the default the engine gave it; any other has none.
	/// </summary>
	public static bool Has(string setting) =>
		// A plain test process has no engine to ask.
		!Engine_AppRoot.IsTestHost && ProjectSettings.HasSetting(setting) &&
		ProjectSettings.Singleton.PropertyGetRevert(setting).VariantType != Variant.Type.Nil;
}
