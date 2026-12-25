using System.Collections.Generic;
using ExitGames.Client.Photon;
using HarmonyLib;
using Liftoff.Multiplayer.GameSetup;
using Liftoff.Multiplayer.Leaderboards;
using LiftoffModKit;
using Photon.Pun;
using Photon.Realtime;

namespace CustomWorlds
{
    /// <summary>Keeps rooms on custom maps private (see RoomRules) and off the leaderboards, and helps a player who lacks the map.</summary>
    internal static class MultiplayerGuard
    {
        private static bool _leaving;

        /// <summary>True when the parts that keep rooms private are in place. The others only help, so the maps can do without them.</summary>
        public static bool Apply(Patcher patcher)
        {
            var me = typeof(MultiplayerGuard);
            var helped = patcher.Patch(AccessTools.Method(typeof(EnvironmentContainer), nameof(EnvironmentContainer.GetEnvironment), new[] { typeof(string) }),
                       me, postfix: nameof(MissingMap), label: "guard: missing map")
                 & patcher.Patch(AccessTools.Method(typeof(ContentSettingsPanel), nameof(ContentSettingsPanel.GameSettingsValid)),
                       me, prefix: nameof(AllowLocalTracks), label: "guard: tracks")
                 & patcher.Patch(AccessTools.Method(typeof(ContentSettingsPanel), nameof(ContentSettingsPanel.GetInvalidSettingsReport)),
                       me, prefix: nameof(AllowLocalTracks), label: "guard: track report");
            if (!helped) Mod.Log.LogWarning("Multiplayer on custom maps may not work fully. The game was probably updated.");
            return patcher.Patch(Reflect.SingleMethod(typeof(PhotonNetwork), typeof(bool),
                       new[] { typeof(string), typeof(RoomOptions), typeof(TypedLobby), typeof(string[]) }, nameOrAlias: "CreateRoom"),
                       me, prefix: nameof(NewRoom), label: "guard: new room")
                 & patcher.Patch(Reflect.SingleMethod(typeof(Room), typeof(bool),
                       new[] { typeof(Hashtable), typeof(Hashtable), typeof(WebFlags) }, nameOrAlias: "SetCustomProperties"),
                       me, prefix: nameof(ChangedRoom), label: "guard: room settings")
                 & patcher.Patch(AccessTools.PropertySetter(typeof(Room), nameof(Room.IsVisible)),
                       me, prefix: nameof(StayPrivate), label: "guard: room visibility");
        }

        private static bool Online => PhotonNetwork.IsConnected && !PhotonNetwork.OfflineMode;
        private static bool IsBoard(object value) => value is CommunityLeaderboardKeyword[];

        private static bool NewRoom(string roomName, RoomOptions roomOptions, ref bool __result)
        {
            PatchStats.Hit("guard: new room");
            return Allowed(Safe.Run("guard: new room", () => RoomRules.Create(roomName, roomOptions, Environments.Has, IsBoard), RoomRules.NeedsPrivate), ref __result);
        }

        private static bool ChangedRoom(Room __instance, Hashtable propertiesToSet, ref bool __result)
        {
            PatchStats.Hit("guard: room settings");
            return Allowed(Safe.Run("guard: room settings", () =>
                RoomRules.Change(__instance.IsVisible, __instance.CustomProperties, propertiesToSet, Environments.Has, IsBoard), RoomRules.NeedsPrivate), ref __result);
        }

        private static bool Allowed(string problem, ref bool result)
        {
            if (problem == null) return true;
            Mod.Log.LogWarning("Stopped a multiplayer room: " + problem);
            Plugin.Instance.Show(problem);
            result = false;
            return false;
        }

        private static void StayPrivate(Room __instance, ref bool value)
        {
            PatchStats.Hit("guard: room visibility");
            if (!value || !Safe.Run("guard: room visibility", () => RoomRules.OnCustomMap(__instance.CustomProperties, Environments.Has), true)) return;
            value = false;
            Plugin.Instance.Show(RoomRules.StaysPrivate);
        }

        /// <summary>
        /// The game uses the level it looks up without checking it. Online, a missing custom map becomes The Drawing Board for the
        /// moment it takes to leave the room, so that the menus stay whole.
        /// </summary>
        private static void MissingMap(EnvironmentContainer __instance, string name, ref Environment __result)
        {
            PatchStats.Hit("guard: missing map");
            if (__result != null || !Environments.IsCustom(name)) return;
            __result = Safe.Run("guard: missing map", () =>
            {
                if (!Online) return null;
                if (!PhotonNetwork.InRoom) _leaving = false;
                if (PhotonNetwork.InRoom && !_leaving && RoomRules.OnCustomMap(PhotonNetwork.CurrentRoom.CustomProperties, id => id == name))
                {
                    _leaving = true;
                    Mod.Log.LogWarning($"Left a room on the map {name}, which isn't installed here");
                    Plugin.Instance.Show($"This game is on the custom map \"{name.Substring(WorldInfo.IdPrefix.Length)}\", which isn't installed on this computer.\nInstall it with the mod loader (Get mods and maps), then join again.");
                    PhotonNetwork.LeaveRoom(false);
                }
                return Environments.Host(__instance);
            });
        }

        /// <summary>
        /// The game wants a room's track to be on the Steam Workshop, so that others can fetch it. A track on a custom map must not
        /// go there, because it can't be opened without the map; everybody has it from the map's pack instead.
        /// </summary>
        private static void AllowLocalTracks(ContentSettingsPanel __instance, List<bool> ___selectedContentVerification)
        {
            PatchStats.Hit("guard: tracks");
            Safe.Run("guard: tracks", () =>
            {
                var level = __instance.SelectedEnvironment;
                if (level == null || !Environments.Has(level.EnvironmentId)) return;
                for (var i = 0; i < ___selectedContentVerification.Count; i++) ___selectedContentVerification[i] = true;
            });
        }
    }
}
