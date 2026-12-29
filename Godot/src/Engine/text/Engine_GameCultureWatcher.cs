using Godot;
using Refii.Host;

namespace Refii.Text;

/// <summary>
/// Polls the guest's active culture code on a 0.5 s cadence so shell UI strings and fonts follow
/// runtime language switches.
/// </summary>
public partial class Engine_GameCultureWatcher : Node
{
	private const double Period = 0.5;

	private double _since = Period;

	private readonly Engine_StatedCulture _stated = new();

	public string LogTag { get; init; } = "culture";

	public override void _Process(double delta)
	{
		_since += delta;
		if (_since < Period)
		{
			return;
		}

		_since = 0;
		if (Engine_GameCulture.Set(_stated.Accept(
			HostBridge.GetCurrentCulture(), gameMade: HostBridge.GetPauseState() is not null)))
		{
			GD.Print($"[{LogTag}] the guest runs in {Engine_GameCulture.Current}");
		}
	}
}
