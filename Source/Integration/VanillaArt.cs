using UnityEngine;
using Verse;

namespace RimRacing.Integration;

// V3: vanilla textures reused by RimRacing commands. Paths are the ones the game itself loads
// (CompLaunchable's launch command, Widgets.InfoCardButton); a missing texture falls back to our own art.
[StaticConstructorOnStartup]
internal static class VanillaArt {
    internal static readonly Texture2D Launch=ContentFinder<Texture2D>.Get("UI/Commands/LaunchShip",false)??RaceUI.Icon("Start");
    internal static readonly Texture2D Info=ContentFinder<Texture2D>.Get("UI/Buttons/InfoButton",false)??RaceUI.Icon("Timing");
}
