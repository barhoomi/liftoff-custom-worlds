using System;
using System.Collections.Generic;
using System.Linq;
using ExitGames.Client.Photon;
using Photon.Realtime;

namespace CustomWorlds
{
    /// <summary>
    /// What a multiplayer room on a custom map may be. Players without the mod look up the level of every room in the public list
    /// without checking that they have it, and one unknown level hides the rest of the list from them. A private room is never in
    /// that list, so a custom map is allowed there only. No Unity or Liftoff calls here: tests/RoomRules runs it without the game.
    /// </summary>
    internal static class RoomRules
    {
        public const string NeedsPrivate = "Custom maps work in private games only.\nTick \"Private game\", type a name for it, and give that name to the others.";
        public const string StaysPrivate = "A game on a custom map can't be public.\nChoose one of Liftoff's own levels first, or make a new game.";

        /// <summary>Changes a new room's settings where needed. Returns why the room can't be made, or null.</summary>
        public static string Create(string roomName, RoomOptions options, Func<string, bool> isCustom, Func<object, bool> isBoard)
        {
            var properties = options?.CustomRoomProperties;
            if (LevelKey(properties, isCustom) == null) return null;
            if (options.IsVisible || string.IsNullOrWhiteSpace(roomName)) return NeedsPrivate;
            foreach (var key in Boards(properties, isBoard)) properties.Remove(key);
            return null;
        }

        /// <summary>The same for changed settings of the room one is in; <paramref name="now"/> is what the room has already.</summary>
        public static string Change(bool visible, Hashtable now, Hashtable change, Func<string, bool> isCustom, Func<object, bool> isBoard)
        {
            var custom = LevelKey(change, isCustom) != null;
            if (custom && visible) return NeedsPrivate;
            var level = LevelKey(now, isCustom);
            // Only what changes is sent, so the level may be missing from it and stay as it is.
            if (!custom && (level == null || change == null || change.ContainsKey(level))) return null;
            // Empty takes the entry off the room; leaving it out would keep the ones of the level before.
            foreach (var key in Boards(change, isBoard)) change[key] = null;
            return null;
        }

        public static bool OnCustomMap(Hashtable properties, Func<string, bool> isCustom) => LevelKey(properties, isCustom) != null;

        // The property's name is obfuscated and may change with a game update; its value is the level's id.
        private static object LevelKey(Hashtable properties, Func<string, bool> isCustom) =>
            properties?.Where(p => p.Value is string s && isCustom(s)).Select(p => p.Key).FirstOrDefault();

        private static List<object> Boards(Hashtable properties, Func<object, bool> isBoard) =>
            properties.Where(p => p.Value != null && isBoard(p.Value)).Select(p => p.Key).ToList();
    }
}
