using System;
using CustomWorlds;
using ExitGames.Client.Photon;
using Photon.Realtime;

// "E" is the level, "T" a track's name, "L" the leaderboard entries. The mod doesn't know these names either.
var failed = 0;
Func<string, bool> has = id => id == "cw_hall" || id == "cw_valley";
Func<object, bool> board = v => v is int[];
void Check(string what, bool ok) { Console.WriteLine((ok ? "ok   " : "FAIL ") + what); if (!ok) failed++; }
Hashtable Of(params object[] p) { var h = new Hashtable(); for (var i = 0; i < p.Length; i += 2) h[p[i]] = p[i + 1]; return h; }
RoomOptions Room(bool visible, Hashtable h) => new RoomOptions { IsVisible = visible, CustomRoomProperties = h };
string New(string name, RoomOptions o) => RoomRules.Create(name, o, has, board);
string Set(bool visible, Hashtable now, Hashtable change) => RoomRules.Change(visible, now, change, has, board);

var official = Of("E", "TheGreen", "L", new[] { 1 });
Check("a public room on a level of the game is left alone", New("", Room(true, official)) == null && official.ContainsKey("L"));
Check("no settings at all", New("x", null) == null && New("x", new RoomOptions()) == null);
Check("a track called like a map doesn't count", New("", Room(true, Of("E", "TheGreen", "T", "cw_something"))) == null);
Check("a public room on a custom map is refused", New("x", Room(true, Of("E", "cw_hall"))) == RoomRules.NeedsPrivate);
Check("a private one without a name is refused", New(" ", Room(false, Of("E", "cw_hall"))) == RoomRules.NeedsPrivate);
var mine = Of("E", "cw_hall", "T", "race", "L", new[] { 1 });
Check("a private one with a name is made, without leaderboards", New("x", Room(false, mine)) == null && !mine.ContainsKey("L") && mine.Count == 2);

Check("a public room can't change to a custom map", Set(true, Of("E", "TheGreen"), Of("E", "cw_hall")) == RoomRules.NeedsPrivate);
var change = Of("E", "cw_hall", "L", new[] { 1 });
Check("a private room can, and its leaderboards go", Set(false, Of("E", "TheGreen", "L", new[] { 2 }), change) == null && change.ContainsKey("L") && change["L"] == null);
change = Of("T", "other race", "L", new[] { 1 });
Check("another race on the same custom map: none either", Set(false, Of("E", "cw_hall"), change) == null && change["L"] == null);
change = Of("E", "TheGreen", "L", new[] { 1 });
Check("back to a level of the game: they stay", Set(false, Of("E", "cw_hall"), change) == null && change["L"] != null);
change = Of("L", new[] { 1 });
Check("a change on a level of the game is left alone", Set(true, Of("E", "TheGreen"), change) == null && change["L"] != null);
Check("small changes pass", Set(false, Of("E", "cw_hall"), Of("state", 3)) == null && Set(true, null, null) == null);
Check("on a custom map or not", RoomRules.OnCustomMap(Of("E", "cw_valley"), has) && !RoomRules.OnCustomMap(Of("E", "TheGreen"), has) && !RoomRules.OnCustomMap(null, has));
return failed;
