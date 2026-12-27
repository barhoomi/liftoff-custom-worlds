using HarmonyLib;
using LiftoffModKit;
using UnityEngine;

namespace CustomWorlds
{
    /// <summary>Lets the radio signal fade outside a map's outline (world.json's `signal`). The game then shows its own picture noise and
    /// signal warning, as it does when you fly too far from the pilot in its own levels.</summary>
    [HarmonyPatch(typeof(RCSignal), nameof(RCSignal.GetSignalStrengthAtPosition))]
    internal static class SignalLoss
    {
        private static SignalEdge _edge;
        private static GameObject _map;

        /// <summary>Until the map's object is gone. Without an edge the signal reaches as far as the game says.</summary>
        public static void Use(SignalEdge edge, GameObject map) { _edge = edge; _map = map; }

        private static void Postfix(Vector3 position, ref float __result)
        {
            if (_edge == null) return;
            if (_map == null) { _edge = null; return; }
            __result *= _edge.At(position.x, position.y, position.z);
        }
    }
}
