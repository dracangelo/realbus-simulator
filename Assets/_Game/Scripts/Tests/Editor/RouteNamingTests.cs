using NUnit.Framework;
using UnityEngine;

/// <summary>
/// A route is named by where it runs, its first and last stops, and numbered in
/// its own city's namespace. The same service must read the same in the
/// importer, the route picker, downloaded assets and the HUD, and normalising
/// twice must change nothing.
/// </summary>
public class RouteNamingTests
{
    [TestCase("8", "NBO-8")]
    [TestCase("NBO-8", "NBO-8")]
    [TestCase("NBO-NBO-8", "NBO-8")]
    [TestCase("nbo_8", "NBO-8")]
    [TestCase("R0", "NBO-R0")]
    [TestCase("NBO-R0R", "NBO-R0R")]
    [TestCase("", "NBO-R")]
    [TestCase("-", "NBO-R")]
    public void NormalizeCode_WithoutACity_UsesNairobisNamespaceOnce(string raw, string expected)
    {
        Assert.That(RouteNaming.NormalizeCode(raw), Is.EqualTo(expected));
    }

    [TestCase("12", "BER", "BER-12")]
    [TestCase("NBO-12", "BER", "BER-12")]
    [TestCase("NBO-BER-12", "BER", "BER-12")]
    [TestCase("BER-12-R", "ber", "BER-12-R")]
    public void NormalizeCode_UsesTheRoutesOwnCity(string raw, string city, string expected)
    {
        Assert.That(RouteNaming.NormalizeCode(raw, null, city), Is.EqualTo(expected));
    }

    [TestCase("Nairobi CBD - Westlands", "Nairobi CBD - Westlands")]
    [TestCase("NBO Nairobi CBD", "Nairobi CBD")]
    [TestCase("NBO-Strand Loop", "Strand Loop")]
    [TestCase("NBO NBO Kencom - Ngong", "Kencom - Ngong")]
    [TestCase("", "City Route")]
    public void NormalizeName_DropsTheOldCityStamp(string raw, string expected)
    {
        Assert.That(RouteNaming.NormalizeName(raw), Is.EqualTo(expected));
    }

    [Test]
    public void NameFromStops_IsStartToEnd()
    {
        Assert.That(RouteNaming.NameFromStops(new[] { "Kencom", "Hilton", "Museum Hill", "Westlands" }),
            Is.EqualTo("Kencom - Westlands"));
    }

    [Test]
    public void NameFromStops_SkipsPlaceholderStopsAtEitherEnd()
    {
        Assert.That(RouteNaming.NameFromStops(new[] { "Stop 928938241", "Minibuses to Westlands", "Sarit Centre", "Bus stop", "" }),
            Is.EqualTo("Minibuses to Westlands - Sarit Centre"));
        Assert.That(RouteNaming.NameFromStops(new[] { "Stop 1", "12", null }), Is.Null, "no real names: keep the route's own name");
        Assert.That(RouteNaming.IsMeaningfulStopName("Haus 11"), Is.True, "a number in a real name is fine");
        Assert.That(RouteNaming.IsMeaningfulStopName("Trufi Stop"), Is.True);
    }

    [Test]
    public void NameFromStops_NamesALoopByItsTerminus()
    {
        Assert.That(RouteNaming.NameFromStops(new[] { "Strand Station", "Stanwell Street", "Strand Station" }),
            Is.EqualTo("Strand Station Loop"));
    }

    [Test]
    public void ReturnRun_ReadsTheOtherWayRound()
    {
        Assert.That(RouteNaming.NameFromStops(new[] { "Westlands", "Museum Hill", "Kencom (Return)" }),
            Is.EqualTo("Westlands - Kencom"));
    }

    [Test]
    public void BusRoute_IsNamedByItsStopsAndStaysIdempotent()
    {
        BusRoute route = ScriptableObject.CreateInstance<BusRoute>();
        try
        {
            route.routeNumber = "NBO-12";
            route.routeName = "NBO S Nordbahnhof - U Bernauer Strasse via U Voltastrasse";
            route.sourceCityCode = "BER";
            route.osmRelationId = 12345;
            route.stops = new[]
            {
                new BusStopData { stopName = "S Nordbahnhof", latitude = 52.53, longitude = 13.38 },
                new BusStopData { stopName = "U Voltastrasse", latitude = 52.54, longitude = 13.39 },
                new BusStopData { stopName = "U Bernauer Strasse", latitude = 52.54, longitude = 13.40 },
            };

            route.EnsureRuntimeData();
            Assert.That(route.routeName, Is.EqualTo("S Nordbahnhof - U Bernauer Strasse"));
            Assert.That(route.routeNumber, Is.EqualTo("BER-12"));
            Assert.That(route.DisplayCode, Is.EqualTo("BER-12"));

            route.EnsureRuntimeData();
            Assert.That(route.routeName, Is.EqualTo("S Nordbahnhof - U Bernauer Strasse"));
            Assert.That(route.routeNumber, Is.EqualTo("BER-12"));
        }
        finally
        {
            Object.DestroyImmediate(route);
        }
    }

    [Test]
    public void BusRoute_WithoutStops_KeepsItsNameWithoutTheStamp()
    {
        BusRoute route = ScriptableObject.CreateInstance<BusRoute>();
        try
        {
            route.routeNumber = "8";
            route.routeName = "NBO CBD - Westlands";
            RouteNaming.Apply(route);
            Assert.That(route.routeName, Is.EqualTo("CBD - Westlands"));
            Assert.That(route.routeNumber, Is.EqualTo("NBO-8"), "a Nairobi route keeps the key its saves use");
        }
        finally
        {
            Object.DestroyImmediate(route);
        }
    }

    [Test]
    public void GrandTour_KeepsItsAuthoredName()
    {
        BusRoute route = ScriptableObject.CreateInstance<BusRoute>();
        try
        {
            route.isGrandTourRoute = true;
            route.routeName = "Nairobi Grand Tour";
            route.stops = new[] { new BusStopData { stopName = "Kencom" }, new BusStopData { stopName = "Westlands" } };
            RouteNaming.Apply(route);
            Assert.That(route.routeName, Is.EqualTo("Nairobi Grand Tour"));
        }
        finally
        {
            Object.DestroyImmediate(route);
        }
    }

    [TestCase("NBO-8", "8")]
    [TestCase("BER-12", "12")]
    [TestCase("TUT1-4", "4")]
    [TestCase("R-3-R", "R-3-R")]
    [TestCase("R0", "R0")]
    public void StripAnyCityCode_LeavesTheServiceNumber(string code, string expected)
    {
        Assert.That(RouteNaming.StripAnyCityCode(code), Is.EqualTo(expected));
    }

    [Test]
    public void ReturnRouteNumber_KeepsSingleNamespace()
    {
        Assert.That(RouteNaming.NormalizeCode("NBO-8-R"), Is.EqualTo("NBO-8-R"));
        Assert.That(RouteNaming.NormalizeCode("8-R"), Is.EqualTo("NBO-8-R"));
    }
}
