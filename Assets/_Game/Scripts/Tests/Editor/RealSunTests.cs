using System;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

/// <summary>
/// Covers the real sun: sunrise and sunset against published times for cities on
/// both sides of the equator, the polar cases, where the sun stands in the sky,
/// each city's clock with its daylight saving, the world calendar, and what the
/// mission briefing tells the driver about the light along the route.
/// </summary>
public class RealSunTests
{
    const double ToleranceMinutes = 4.0;

    // Published sunrise and sunset (local clock, daylight saving included).
    [TestCase("London summer solstice", 51.5074, -0.1278, 2024, 6, 21, 1.0, "04:43", "21:21")]
    [TestCase("London winter solstice", 51.5074, -0.1278, 2024, 12, 21, 0.0, "08:04", "15:53")]
    [TestCase("Hamburg winter solstice", 53.5511, 9.9937, 2024, 12, 21, 1.0, "08:34", "15:59")]
    [TestCase("Sydney winter solstice", -33.8688, 151.2093, 2024, 6, 21, 10.0, "07:00", "16:54")]
    [TestCase("New York summer", 40.7128, -74.0060, 2024, 6, 20, -4.0, "05:25", "20:31")]
    [TestCase("Tokyo summer solstice", 35.6762, 139.6503, 2024, 6, 21, 9.0, "04:25", "19:00")]
    public void Sun_RisesAndSetsWhenThePublishedTablesSay(string place, double lat, double lon,
        int year, int month, int day, double utcOffset, string sunrise, string sunset)
    {
        var sun = SolarCalculator.DayFor(lat, lon, new DateTime(year, month, day), utcOffset);
        Assert.That(sun.kind, Is.EqualTo(SolarCalculator.DayKind.Normal), place);
        Assert.That(sun.sunriseMinutes, Is.EqualTo(Minutes(sunrise)).Within(ToleranceMinutes), $"{place} sunrise");
        Assert.That(sun.sunsetMinutes, Is.EqualTo(Minutes(sunset)).Within(ToleranceMinutes), $"{place} sunset");
    }

    [Test]
    public void Sun_NairobiKeepsAnEquatorialDayAllYear()
    {
        foreach (int month in new[] { 1, 3, 6, 9, 12 })
        {
            var sun = SolarCalculator.DayFor(-1.2864, 36.8172, new DateTime(2024, month, 21), 3.0);
            Assert.That(sun.DaylightMinutes, Is.EqualTo(12 * 60 + 7).Within(12), $"month {month}: about twelve hours of day");
            Assert.That(sun.sunriseMinutes, Is.InRange(Minutes("06:10"), Minutes("06:50")), $"month {month} sunrise");
        }
    }

    [Test]
    public void Sun_NeverRisesInPolarWinterAndNeverSetsInPolarSummer()
    {
        var winter = SolarCalculator.DayFor(69.65, 18.96, new DateTime(2024, 12, 21), 1.0);
        var summer = SolarCalculator.DayFor(69.65, 18.96, new DateTime(2024, 6, 21), 2.0);
        Assert.That(winter.kind, Is.EqualTo(SolarCalculator.DayKind.PolarNight), "Tromsø in December");
        Assert.That(winter.DaylightMinutes, Is.EqualTo(0));
        Assert.That(summer.kind, Is.EqualTo(SolarCalculator.DayKind.PolarDay), "Tromsø in June");
        Assert.That(summer.DaylightMinutes, Is.EqualTo(1440));
    }

    [Test]
    public void Sun_StandsSouthAtNoonInTheNorthAndNorthInTheSouth()
    {
        var london = SolarCalculator.DayFor(51.5074, -0.1278, new DateTime(2024, 6, 21), 1.0);
        var londonNoon = SolarCalculator.PositionAtLocal(51.5074, -0.1278, new DateTime(2024, 6, 21), london.solarNoonMinutes, 1.0);
        Assert.That(londonNoon.elevation, Is.EqualTo(61.9).Within(0.5), "London's midsummer noon sun");
        Assert.That(Mathf.Abs(Mathf.DeltaAngle((float)londonNoon.azimuth, 180f)), Is.LessThan(2f), "due south");

        var sydney = SolarCalculator.DayFor(-33.8688, 151.2093, new DateTime(2024, 6, 21), 10.0);
        var sydneyNoon = SolarCalculator.PositionAtLocal(-33.8688, 151.2093, new DateTime(2024, 6, 21), sydney.solarNoonMinutes, 10.0);
        Assert.That(sydneyNoon.elevation, Is.EqualTo(32.7).Within(0.5), "Sydney's midwinter noon sun is low");
        Assert.That(Mathf.Abs(Mathf.DeltaAngle((float)sydneyNoon.azimuth, 0f)), Is.LessThan(2f), "due north");
    }

    [Test]
    public void Sun_RisesInTheEastSetsInTheWestAndSitsOnTheHorizonAtSunrise()
    {
        var date = new DateTime(2024, 6, 21);
        var london = SolarCalculator.DayFor(51.5074, -0.1278, date, 1.0);
        var rising = SolarCalculator.PositionAtLocal(51.5074, -0.1278, date, london.sunriseMinutes, 1.0);
        var setting = SolarCalculator.PositionAtLocal(51.5074, -0.1278, date, london.sunsetMinutes, 1.0);
        Assert.That(rising.elevation, Is.EqualTo(0.0).Within(1.0), "on the horizon at sunrise");
        Assert.That(rising.azimuth, Is.InRange(40.0, 60.0), "a midsummer sun rises in the north-east");
        Assert.That(setting.azimuth, Is.InRange(300.0, 320.0), "and sets in the north-west");

        var sydney = SolarCalculator.PositionAtLocal(-33.8688, 151.2093, date, Minutes("16:30"), 10.0);
        Assert.That(sydney.azimuth, Is.InRange(280.0, 310.0), "a midwinter Sydney afternoon sun is in the west-north-west");
    }

    // ── City clocks ──────────────────────────────────────────────────

    [TestCase("London", "GB", 2024, 7, 1, 1.0)]
    [TestCase("London", "GB", 2024, 1, 15, 0.0)]
    [TestCase("Hamburg", "DE", 2024, 12, 21, 1.0)]
    [TestCase("New York", "US", 2024, 7, 4, -4.0)]
    [TestCase("New York", "US", 2024, 1, 15, -5.0)]
    [TestCase("Seattle", "US", 2024, 7, 4, -7.0)]
    [TestCase("Sydney", "AU", 2024, 1, 15, 11.0)]
    [TestCase("Sydney", "AU", 2024, 7, 15, 10.0)]
    [TestCase("Brisbane", "AU", 2024, 1, 15, 10.0)]
    [TestCase("Auckland", "NZ", 2024, 1, 15, 13.0)]
    [TestCase("Nairobi", "KE", 2024, 7, 1, 3.0)]
    [TestCase("Delhi", "IN", 2024, 7, 1, 5.5)]
    [TestCase("Cairo", "EG", 2024, 8, 1, 3.0)]
    [TestCase("Cairo", "EG", 2024, 12, 1, 2.0)]
    [TestCase("Sao Paulo", "BR", 2024, 1, 15, -3.0)]
    public void Clock_EachCityKeepsItsOwnTimeAndDaylightSaving(string city, string country,
        int year, int month, int day, double expectedOffset)
    {
        var zone = CityTimeZone.Resolve(city, country, 0);
        Assert.That(zone.OffsetOn(new DateTime(year, month, day)), Is.EqualTo(expectedOffset).Within(1e-9), city);
    }

    [Test]
    public void Clock_DaylightSavingChangesOnTheRightSundays()
    {
        // 2024: Europe 31 March to 27 October; North America 10 March to 3 November.
        Assert.IsFalse(CityTimeZone.IsDaylightSaving(CityTimeZone.DstRule.Europe, new DateTime(2024, 3, 30)));
        Assert.IsTrue(CityTimeZone.IsDaylightSaving(CityTimeZone.DstRule.Europe, new DateTime(2024, 3, 31)));
        Assert.IsTrue(CityTimeZone.IsDaylightSaving(CityTimeZone.DstRule.Europe, new DateTime(2024, 10, 26)));
        Assert.IsFalse(CityTimeZone.IsDaylightSaving(CityTimeZone.DstRule.Europe, new DateTime(2024, 10, 27)));
        Assert.IsFalse(CityTimeZone.IsDaylightSaving(CityTimeZone.DstRule.NorthAmerica, new DateTime(2024, 3, 9)));
        Assert.IsTrue(CityTimeZone.IsDaylightSaving(CityTimeZone.DstRule.NorthAmerica, new DateTime(2024, 3, 10)));
        Assert.IsTrue(CityTimeZone.IsDaylightSaving(CityTimeZone.DstRule.NorthAmerica, new DateTime(2024, 11, 2)));
        Assert.IsFalse(CityTimeZone.IsDaylightSaving(CityTimeZone.DstRule.NorthAmerica, new DateTime(2024, 11, 3)));
        // Southern hemisphere: 2024 ends 7 April, starts 6 October (Australia) / 29 September (NZ).
        Assert.IsTrue(CityTimeZone.IsDaylightSaving(CityTimeZone.DstRule.SouthEastAustralia, new DateTime(2024, 4, 6)));
        Assert.IsFalse(CityTimeZone.IsDaylightSaving(CityTimeZone.DstRule.SouthEastAustralia, new DateTime(2024, 4, 7)));
        Assert.IsTrue(CityTimeZone.IsDaylightSaving(CityTimeZone.DstRule.SouthEastAustralia, new DateTime(2024, 10, 6)));
        Assert.IsTrue(CityTimeZone.IsDaylightSaving(CityTimeZone.DstRule.NewZealand, new DateTime(2024, 9, 29)));
        Assert.IsFalse(CityTimeZone.IsDaylightSaving(CityTimeZone.DstRule.NewZealand, new DateTime(2024, 9, 28)));
    }

    [Test]
    public void Clock_UnlistedCitiesFallBackToTheirCountryThenTheirLongitude()
    {
        var lagos = CityTimeZone.Resolve("Lagos", "NG", 3.38);
        Assert.That(lagos.standardOffsetHours, Is.EqualTo(1.0));
        Assert.That(lagos.source, Is.EqualTo("country"));

        var lyon = CityTimeZone.Resolve("Lyon", "FR", 4.83);
        Assert.That(lyon.OffsetOn(new DateTime(2024, 7, 1)), Is.EqualTo(2.0), "a French city gets French summer time");

        var denver = CityTimeZone.Resolve("Denver", "US", -104.99);
        Assert.That(denver.standardOffsetHours, Is.EqualTo(-7.0), "a city in a multi-zone country is placed by longitude");
        Assert.That(denver.source, Is.EqualTo("longitude"));

        Assert.That(CityTimeZone.Resolve("hamburg", null, 0).standardOffsetHours, Is.EqualTo(1.0), "city names are not case sensitive");
    }

    // ── The world clock ──────────────────────────────────────────────

    [Test]
    public void World_LondonInJuneIsLightAtNineAndHamburgInDecemberIsDarkAtHalfFour()
    {
        WithClock(clock =>
        {
            clock.SetCalendarDate(new DateTime(2024, 6, 21), false);
            clock.SetLocation("London", 51.5074, -0.1278, CityTimeZone.Resolve("London", "GB", -0.1278), false);
            clock.SetTimeOfDay(21 * 60);
            Assert.IsTrue(clock.RealSunActive);
            Assert.IsFalse(clock.IsNight, "a June evening in London is still light at 21:00");
            Assert.That(clock.SunElevationDegrees, Is.GreaterThan(0f));
            Assert.That(clock.SunsetMinutes, Is.EqualTo(Minutes("21:21")).Within(ToleranceMinutes));

            clock.SetCalendarDate(new DateTime(2024, 12, 21), false);
            clock.SetLocation("Hamburg", 53.5511, 9.9937, CityTimeZone.Resolve("Hamburg", "DE", 9.9937), false);
            clock.SetTimeOfDay(16 * 60 + 30);
            Assert.IsTrue(clock.IsNight, "Hamburg is dark by half past four in December");
            Assert.That(clock.ArtificialLightFactor, Is.GreaterThan(0.4f), "street lights and headlights are on");

            clock.SetTimeOfDay(12 * 60 + 15);
            Assert.That(clock.SunElevationDegrees, Is.InRange(10f, 15f), "and its noon sun barely clears the rooftops");
        });
    }

    [Test]
    public void World_TheSunMovesThroughTheNorthernSkyInSydney()
    {
        WithClock(clock =>
        {
            clock.SetCalendarDate(new DateTime(2024, 6, 21), false);
            clock.SetLocation("Sydney", -33.8688, 151.2093, CityTimeZone.Resolve("Sydney", "AU", 151.2093), false);
            clock.SetTimeOfDay(12 * 60);
            Assert.That(Mathf.Abs(Mathf.DeltaAngle(clock.SunAzimuthDegrees, 0f)), Is.LessThan(20f));
            Vector3 toSun = clock.GetSunDirection();
            Assert.That(toSun.z, Is.GreaterThan(0.5f), "the light comes from the north (+Z)");
        });
    }

    [Test]
    public void World_WithoutAPlaceOrWithTheRealSunOffTheFallbackArcIsUnchanged()
    {
        WithClock(clock =>
        {
            clock.SetTimeOfDay(720f);
            Assert.IsFalse(clock.RealSunActive, "no city, no real sun");
            Assert.That(clock.SunElevationDegrees, Is.EqualTo(clock.noonSunElevation).Within(0.01f));
            Assert.That(clock.SunriseMinutes, Is.EqualTo(clock.sunriseMinutes));

            clock.SetLocation("London", 51.5074, -0.1278, CityTimeZone.Resolve("London", "GB", 0), false);
            clock.useRealSun = false;
            clock.SetTimeOfDay(720f);
            Assert.IsFalse(clock.RealSunActive);
            Assert.That(clock.SunElevationDegrees, Is.EqualTo(clock.noonSunElevation).Within(0.01f));
        });
    }

    [Test]
    public void Calendar_TurnsOverAtMidnightAndFixedDatesStayInTheirMonth()
    {
        Assert.IsTrue(TimeOfDaySystem.CrossedMidnight(1439.5f, 0.4f));
        Assert.IsFalse(TimeOfDaySystem.CrossedMidnight(0.4f, 1439.5f), "running backwards is not a new day");
        Assert.IsFalse(TimeOfDaySystem.CrossedMidnight(600f, 540f), "a timetable set back an hour is not a new day");
        Assert.IsFalse(TimeOfDaySystem.CrossedMidnight(600f, 601f));

        Assert.That(TimeOfDaySystem.FixedDateIn(2023, 2, 31), Is.EqualTo(new DateTime(2023, 2, 28)));
        Assert.That(TimeOfDaySystem.FixedDateIn(2024, 2, 31), Is.EqualTo(new DateTime(2024, 2, 29)));
        Assert.That(TimeOfDaySystem.FixedDateIn(2024, 13, 1), Is.EqualTo(new DateTime(2024, 12, 1)));

        WithClock(clock =>
        {
            clock.calendar = TimeOfDaySystem.CalendarSource.FixedDate;
            clock.fixedMonth = 12;
            clock.fixedDay = 31;
            clock.ResetCalendar();
            Assert.That(clock.CalendarDate.Month, Is.EqualTo(12));
            Assert.That(clock.CalendarDate.Day, Is.EqualTo(31));
            clock.AdvanceCalendarDays(1);
            Assert.That(clock.CalendarDate.Month, Is.EqualTo(1), "New Year's Eve turns into January");

            clock.calendar = TimeOfDaySystem.CalendarSource.Today;
            clock.ResetCalendar();
            Assert.That(clock.CalendarDate, Is.EqualTo(DateTime.Now.Date));
        });
    }

    [Test]
    public void Calendar_CitySeasonsFollowTheWorldDate()
    {
        var city = ScriptableObject.CreateInstance<CityDefinition>();
        city.snowSeasonMonths = new[] { 12, 1, 2 };
        city.rainySeasonMonths = new[] { 3, 4, 5 };
        WithClock(clock =>
        {
            InvokePrivate(clock, "Awake");
            clock.SetCalendarDate(new DateTime(2024, 1, 15), false);
            Assert.IsTrue(city.IsSnowSeason());
            Assert.IsFalse(city.IsRainySeason());
            clock.SetCalendarDate(new DateTime(2024, 4, 15), false);
            Assert.IsFalse(city.IsSnowSeason());
            Assert.IsTrue(city.IsRainySeason());
        });
        UnityEngine.Object.DestroyImmediate(city);
    }

    // ── Briefing ─────────────────────────────────────────────────────

    [Test]
    public void Briefing_SaysWhereAlongTheRouteTheStreetTurnsDark()
    {
        var date = new DateTime(2024, 12, 21);
        var day = new SolarCalculator.Day
        {
            kind = SolarCalculator.DayKind.Normal, sunriseMinutes = 8 * 60 + 34, sunsetMinutes = 15 * 60 + 59
        };

        string crossing = MissionBriefingUI.DaylightSummary(date, day, new[] { 900f, 940f, 970f, 1000f });
        StringAssert.Contains("Sat 21 Dec", crossing);
        StringAssert.Contains("Sunrise 08:34 AM", crossing);
        StringAssert.Contains("Sunset 03:59 PM", crossing);
        StringAssert.Contains("Dark from stop 3", crossing);

        StringAssert.Contains("All in daylight", MissionBriefingUI.DaylightSummary(date, day, new[] { 600f, 700f }));
        StringAssert.Contains("Night run", MissionBriefingUI.DaylightSummary(date, day, new[] { 1100f, 1300f }));
        StringAssert.Contains("Light from stop 2", MissionBriefingUI.DaylightSummary(date, day, new[] { 480f, 540f }));
        StringAssert.Contains("Dark from stop 2", MissionBriefingUI.DaylightSummary(date, day, new[] { 900f, 1440f + 1000f }),
            "a long compressed run past midnight is read on the wrapped clock");

        var polar = new SolarCalculator.Day { kind = SolarCalculator.DayKind.PolarNight };
        StringAssert.Contains("Polar night", MissionBriefingUI.DaylightSummary(date, polar, new[] { 600f }));
    }

    // ── Helpers ──────────────────────────────────────────────────────

    static double Minutes(string hhmm)
    {
        var parts = hhmm.Split(':');
        return int.Parse(parts[0]) * 60 + int.Parse(parts[1]);
    }

    static void WithClock(Action<TimeOfDaySystem> body)
    {
        var go = new GameObject("RealSunTestClock");
        var clock = go.AddComponent<TimeOfDaySystem>();
        clock.advanceTimeAutomatically = false;
        try { body(clock); }
        finally { UnityEngine.Object.DestroyImmediate(go); }
    }

    static void InvokePrivate(object target, string method)
    {
        var info = target.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(info, $"{target.GetType().Name}.{method} must exist");
        info.Invoke(target, null);
    }
}
