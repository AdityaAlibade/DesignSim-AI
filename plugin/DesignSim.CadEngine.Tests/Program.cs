using DesignSim.CadEngine.Models;
using DesignSim.CadEngine.Utilities;

var passed = 0;
var failed = 0;

void AssertTrue(string name, bool condition)
{
    if (condition)
    {
        passed++;
        Console.WriteLine($"[PASS] {name}");
    }
    else
    {
        failed++;
        Console.WriteLine($"[FAIL] {name}");
    }
}

void AssertThrows<TException>(string name, Action action) where TException : Exception
{
    try
    {
        action();
        failed++;
        Console.WriteLine($"[FAIL] {name} (expected {typeof(TException).Name}, no exception thrown)");
    }
    catch (TException)
    {
        passed++;
        Console.WriteLine($"[PASS] {name}");
    }
}

// 1. Valid geometry inputs
GeometryValidator.ValidateLine(new LineParameters(new Point3D(0, 0, 0), new Point3D(100, 50, 0)));
GeometryValidator.ValidateRectangle(new RectangleParameters(new Point3D(0, 0, 0), 100, 60));
GeometryValidator.ValidateCircle(new CircleParameters(new Point3D(0, 0, 0), 25));
GeometryValidator.ValidateBox(new BoxParameters(new Point3D(0, 0, 0), 100, 60, 5));
GeometryValidator.ValidateCylinder(new CylinderParameters(new Point3D(0, 0, 0), 20, 50));
GeometryValidator.ValidatePlateWithHole(new PlateWithHoleParameters(new Point3D(0, 0, 0), 100, 60, 5, 10, 50, 30));
AssertTrue("Valid Day 1 geometry parameters accepted", true);

// 2. Invalid dimensions
AssertThrows<ArgumentOutOfRangeException>("Reject zero length", () =>
    GeometryValidator.ValidateBox(new BoxParameters(new Point3D(0, 0, 0), 0, 60, 5)));

AssertThrows<ArgumentOutOfRangeException>("Reject negative thickness", () =>
    GeometryValidator.ValidateBox(new BoxParameters(new Point3D(0, 0, 0), 100, 60, -5)));

AssertThrows<ArgumentOutOfRangeException>("Reject zero radius", () =>
    GeometryValidator.ValidateCylinder(new CylinderParameters(new Point3D(0, 0, 0), 0, 50)));

AssertThrows<ArgumentOutOfRangeException>("Reject NaN dimension", () =>
    GeometryValidator.ValidateBox(new BoxParameters(new Point3D(0, 0, 0), double.NaN, 60, 5)));

AssertThrows<ArgumentOutOfRangeException>("Reject Infinity dimension", () =>
    GeometryValidator.ValidateCylinder(new CylinderParameters(new Point3D(0, 0, 0), 20, double.PositiveInfinity)));

AssertThrows<ArgumentException>("Reject identical line endpoints", () =>
    GeometryValidator.ValidateLine(new LineParameters(new Point3D(10, 10, 0), new Point3D(10, 10, 0))));

AssertThrows<ArgumentException>("Reject hole outside plate", () =>
    GeometryValidator.ValidatePlateWithHole(new PlateWithHoleParameters(new Point3D(0, 0, 0), 100, 60, 5, 10, 98, 30)));

AssertThrows<ArgumentException>("Reject hole diameter larger than plate width", () =>
    GeometryValidator.ValidatePlateWithHole(new PlateWithHoleParameters(new Point3D(0, 0, 0), 100, 60, 5, 70, 50, 30)));

// 3. Analytical volume expectations
double boxVol = GeometryVolumeCalculator.BoxVolume(100, 60, 5);
AssertTrue("Expected box volume == 30000 mm^3", Math.Abs(boxVol - 30000.0) < 1e-6);

double cylVol = GeometryVolumeCalculator.CylinderVolume(20, 50);
AssertTrue("Expected cylinder volume ~= 62831.85 mm^3", Math.Abs(cylVol - (Math.PI * 400.0 * 50.0)) < 1e-6);

double extVol = GeometryVolumeCalculator.BoxVolume(100, 60, 10);
AssertTrue("Expected extrusion volume == 60000 mm^3", Math.Abs(extVol - 60000.0) < 1e-6);

double holePlateVol = GeometryVolumeCalculator.PlateWithThroughHoleVolume(100, 60, 5, 10);
double expectedHolePlateVol = 30000.0 - Math.PI * 25.0 * 5.0;
AssertTrue("Expected plate-with-hole volume ~= 29607.30 mm^3", Math.Abs(holePlateVol - expectedHolePlateVol) < 1e-6);

var mp = new MountingPlateParameters(new Point3D(0, 0, 0), 100, 60, 5, 4, 8, 10);
var corners = GeometryValidator.ResolveSymmetricCornerHoles(mp);
AssertTrue("4-corner mounting plate resolves 4 symmetric holes", corners.Count == 4);
double mpVol = GeometryVolumeCalculator.MountingPlateVolume(100, 60, 5, 4, 8);
AssertTrue("Expected 4-hole mounting plate volume ~= 28994.690 mm^3", Math.Abs(mpVol - 28994.690351) < 1e-3);

Console.WriteLine($"\nSummary: {passed} passed, {failed} failed.");
return failed == 0 ? 0 : 1;
