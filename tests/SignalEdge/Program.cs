using System;
using System.IO;
using CustomWorlds;

var failed = 0;
void Check(string what, float got, float want) { var ok = Math.Abs(got - want) < 1e-4f; Console.WriteLine($"{(ok ? "ok   " : "FAIL ")}{what}: {got}, expected {want}"); if (!ok) failed++; }

// An L: 100 by 100 m without its far right quarter. Full to 60 m up, gone 80 m further.
var corners = new[] { new float[] { 0, 0 }, new float[] { 100, 0 }, new float[] { 100, 50 }, new float[] { 50, 50 }, new float[] { 50, 100 }, new float[] { 0, 100 } };
var turned = (float[][])corners.Clone();
Array.Reverse(turned);
foreach (var (way, outline) in new[] { ("", corners), (", corners the other way round", turned) })
{
    var edge = new SignalEdge(outline, 60, 80);
    Check("inside" + way, edge.At(20, 5, 20), 1);
    Check("just inside" + way, edge.At(99.9f, 60, 25), 1);
    Check("20 m outside" + way, edge.At(120, 5, 25), .75f);
    Check("outside past a corner" + way, edge.At(-30, 5, -40), 1 - 50 / 80f);
    Check("in the L's missing quarter" + way, edge.At(70, 5, 90), .75f);
    Check("80 m outside" + way, edge.At(20, 5, -80), 0);
    Check("far away" + way, edge.At(5000, 5, 5000), 0);
    Check("40 m too high" + way, edge.At(20, 100, 20), .5f);
    Check("outside and too high" + way, edge.At(130, 100, 25), 1 - 50 / 80f);
    Check("under the map" + way, edge.At(20, -5, 20), 1);
}
foreach (var bad in new Action[] { () => new SignalEdge(new[] { corners[0], corners[1] }, 60, 80), () => new SignalEdge(corners, 60, 0) })
    try { bad(); Console.WriteLine("FAIL a wrong edge was taken"); failed++; } catch (InvalidDataException e) { Console.WriteLine("ok   refused: " + e.Message); }
return failed;
