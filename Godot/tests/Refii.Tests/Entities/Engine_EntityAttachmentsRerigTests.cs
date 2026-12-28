using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using GdUnit4;
using Godot;
using Refii.Entities;
using Refii.Host;
using static GdUnit4.Assertions;

namespace Refii.Tests;

/// <summary>
/// Changing clothes gives the hero a new skeleton while the guest's attachment list stays as it
/// was, so the weapons on the back must keep their records through it (#125).
/// </summary>
[TestSuite]
public sealed class Engine_EntityAttachmentsRerigTests
{
    private const uint Hero = 0x1000u;
    private const uint Sword = 0x2000u;
    private const uint Villager = 0x3000u;
    private const uint Mug = 0x4000u;

    private static HostBridge.AttachmentRecord Stated(uint child, uint parent, uint ticket, string dummy)
    {
        var record = new HostBridge.AttachmentRecord
        {
            ChildAddr = child, ParentAddr = parent, Ticket = ticket,
            M0 = 1f, M5 = 1f, M10 = 1f, M15 = 1f, M12 = 0.25f,
        };
        Encoding.ASCII.GetBytes(dummy).CopyTo(
            MemoryMarshal.AsBytes(MemoryMarshal.CreateSpan(ref record.Name0, 8)));
        return record;
    }

    private static HostBridge.AttachmentRecord[] List() => new[]
    {
        Stated(Sword, Hero, 7u, "Character.Carry.SheathWeaponBack"),
        Stated(Mug, Villager, 8u, "Character.Carry.Hand.Right"),
    };

    [TestCase]
    [RequireGodotRuntime]
    public void AnOutfitChangeKeepsTheWeaponOnTheHero()
    {
        var attachments = new Engine_EntityAttachments();
        attachments.Fold(List());
        int version = attachments.Version;

        attachments.Rerigged(Hero);

        AssertThat(attachments.ParentOf(Sword)).IsEqual(Hero);
        AssertThat(attachments.ParentOf(Mug)).IsEqual(Villager);
        AssertThat(attachments.Version).IsEqual(version);
    }

    [TestCase]
    [RequireGodotRuntime]
    public void ARetiredEntityMakesTheNextRefreshReadTheWholeList()
    {
        var attachments = new Engine_EntityAttachments();
        attachments.Fold(List());

        attachments.Forget(Hero);
        AssertThat(attachments.ParentOf(Sword)).IsEqual(0u);
        AssertThat(attachments.ParentOf(Mug)).IsEqual(Villager);
        AssertThat(attachments.WillReadWholeList).IsTrue();

        // The same list again, unchanged, puts the weapon back.
        attachments.Fold(List());
        AssertThat(attachments.ParentOf(Sword)).IsEqual(Hero);
    }

    [TestCase]
    public void TheMeshChangeReRigsWithoutForgettingWhatIsCarried()
    {
        string source = ReadGameEntities();
        AssertThat(source).Contains("_attachments.Rerigged(entity.Address)");
        AssertThat(source.Contains("_attachments.Forget(entity.Address)", StringComparison.Ordinal)).IsFalse();
    }

    private static string ReadGameEntities()
    {
        for (string? dir = AppContext.BaseDirectory; !string.IsNullOrEmpty(dir); dir = Path.GetDirectoryName(dir))
        {
            string file = Path.Combine(dir, "Godot", "src", "game", "GameEntities.cs");
            if (File.Exists(file))
            {
                return File.ReadAllText(file);
            }
        }

        throw new FileNotFoundException("GameEntities.cs was not found above the test directory.");
    }
}
