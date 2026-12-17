using System;

/// <summary>
/// Where the sun really is, for any city on any date.
///
/// The world clock used to drive one equatorial sun everywhere: up at 06:00, down
/// at 18:00, 68 degrees at noon, east to west. Hamburg in December was as bright at
/// half past four as Nairobi, London in June was dark by six, and in Sydney the sun
/// crossed the southern sky. These are the NOAA solar equations (the ones behind the
/// NOAA solar calculator, accurate to about a minute for sunrise and sunset between
/// the polar circles), so each city gets its own day length, noon height and
/// direction of the sun - and the polar cases where it never rises or never sets.
///
/// Everything is pure and in double precision: dates near 2000 lose minutes in
/// single precision.
/// </summary>
public static class SolarCalculator
{
    /// <summary>Elevation of the sun's centre at the moment of sunrise and sunset: its radius plus refraction.</summary>
    public const double SunriseElevationDegrees = -0.833;

    public struct Position
    {
        /// <summary>Degrees above the horizon, corrected for refraction; negative after sunset.</summary>
        public double elevation;
        /// <summary>Compass bearing in degrees, clockwise from north (the game's +Z).</summary>
        public double azimuth;
    }

    public enum DayKind { Normal, PolarDay, PolarNight }

    /// <summary>One local day's sun: sunrise, solar noon and sunset in local clock minutes.</summary>
    public struct Day
    {
        public DayKind kind;
        /// <summary>Local clock minutes, 0 to 1440. For a polar day 0, for a polar night solar noon.</summary>
        public double sunriseMinutes;
        public double solarNoonMinutes;
        /// <summary>Local clock minutes. For a polar day 1440, for a polar night solar noon.</summary>
        public double sunsetMinutes;
        /// <summary>Sun elevation at solar noon, in degrees.</summary>
        public double noonElevation;
        public double DaylightMinutes => Math.Max(0.0, sunsetMinutes - sunriseMinutes);
    }

    // ── Position ─────────────────────────────────────────────────────

    /// <summary>The sun's elevation and bearing seen from a place at an instant (UTC).</summary>
    public static Position PositionAt(double latitude, double longitude, DateTime utc)
    {
        double jc = JulianCentury(utc);
        Orbit(jc, out double declination, out double equationOfTime);

        double minutesUtc = utc.TimeOfDay.TotalMinutes;
        double trueSolarMinutes = Mod(minutesUtc + equationOfTime + 4.0 * longitude, 1440.0);
        double hourAngle = trueSolarMinutes / 4.0 - 180.0;

        double lat = latitude * Deg;
        double dec = declination * Deg;
        double ha = hourAngle * Deg;

        double cosZenith = Math.Sin(lat) * Math.Sin(dec) + Math.Cos(lat) * Math.Cos(dec) * Math.Cos(ha);
        cosZenith = Clamp(cosZenith, -1.0, 1.0);
        double zenith = Math.Acos(cosZenith);
        double elevation = 90.0 - zenith / Deg;

        // Bearing from the spherical triangle; atan2 stays defined at the poles and at noon.
        double azimuth = Math.Atan2(
            Math.Sin(ha),
            Math.Cos(ha) * Math.Sin(lat) - Math.Tan(dec) * Math.Cos(lat)) / Deg + 180.0;

        return new Position
        {
            elevation = elevation + Refraction(elevation),
            azimuth = Mod(azimuth, 360.0)
        };
    }

    /// <summary>
    /// The sun's position for a local clock reading. <paramref name="localDate"/>
    /// supplies the day; <paramref name="localMinutes"/> the time on the city's clock.
    /// </summary>
    public static Position PositionAtLocal(double latitude, double longitude, DateTime localDate,
        double localMinutes, double utcOffsetHours)
    {
        DateTime utc = DateTime.SpecifyKind(localDate.Date, DateTimeKind.Utc)
            .AddMinutes(localMinutes - utcOffsetHours * 60.0);
        return PositionAt(latitude, longitude, utc);
    }

    // ── Sunrise and sunset ───────────────────────────────────────────

    /// <summary>
    /// Sunrise, solar noon and sunset on a local date, in that city's clock minutes.
    /// The orbit is evaluated at the day's solar noon, which keeps the result within
    /// a minute or two of an iterated solution - closer than anyone can see.
    /// </summary>
    public static Day DayFor(double latitude, double longitude, DateTime localDate, double utcOffsetHours)
    {
        // Solar noon falls near 12:00 local solar time, which is 720 - 4 x longitude
        // minutes after midnight UTC on the same calendar date; the orbit is read there.
        DateTime instant = DateTime.SpecifyKind(localDate.Date, DateTimeKind.Utc)
            .AddMinutes(720.0 - 4.0 * longitude);
        Orbit(JulianCentury(instant), out double declination, out double equationOfTime);

        double solarNoonLocal = 720.0 - 4.0 * longitude - equationOfTime + utcOffsetHours * 60.0;
        double noonElevation = 90.0 - Math.Abs(latitude - declination);

        double lat = latitude * Deg;
        double dec = declination * Deg;
        double cosHourAngle = (Math.Cos((90.0 - SunriseElevationDegrees) * Deg) - Math.Sin(lat) * Math.Sin(dec))
                              / (Math.Cos(lat) * Math.Cos(dec));

        var day = new Day { solarNoonMinutes = solarNoonLocal, noonElevation = noonElevation };
        if (cosHourAngle <= -1.0)
        {
            day.kind = DayKind.PolarDay;
            day.sunriseMinutes = 0.0;
            day.sunsetMinutes = 1440.0;
        }
        else if (cosHourAngle >= 1.0)
        {
            day.kind = DayKind.PolarNight;
            day.sunriseMinutes = solarNoonLocal;
            day.sunsetMinutes = solarNoonLocal;
        }
        else
        {
            double halfDayMinutes = Math.Acos(cosHourAngle) / Deg * 4.0;
            day.kind = DayKind.Normal;
            day.sunriseMinutes = solarNoonLocal - halfDayMinutes;
            day.sunsetMinutes = solarNoonLocal + halfDayMinutes;
        }
        return day;
    }

    // ── NOAA orbit terms ─────────────────────────────────────────────

    const double Deg = Math.PI / 180.0;

    static double JulianCentury(DateTime utc)
    {
        // Julian day from the .NET tick count: day 0001-01-01 is JD 1721425.5.
        double julianDay = utc.Ticks / (double)TimeSpan.TicksPerDay + 1721425.5;
        return (julianDay - 2451545.0) / 36525.0;
    }

    /// <summary>Declination in degrees and equation of time in minutes for a Julian century.</summary>
    static void Orbit(double jc, out double declination, out double equationOfTime)
    {
        double meanLongitude = Mod(280.46646 + jc * (36000.76983 + jc * 0.0003032), 360.0);
        double meanAnomaly = 357.52911 + jc * (35999.05029 - 0.0001537 * jc);
        double eccentricity = 0.016708634 - jc * (0.000042037 + 0.0000001267 * jc);

        double m = meanAnomaly * Deg;
        double centre = Math.Sin(m) * (1.914602 - jc * (0.004817 + 0.000014 * jc))
                        + Math.Sin(2 * m) * (0.019993 - 0.000101 * jc)
                        + Math.Sin(3 * m) * 0.000289;
        double trueLongitude = meanLongitude + centre;
        double omega = (125.04 - 1934.136 * jc) * Deg;
        double apparentLongitude = trueLongitude - 0.00569 - 0.00478 * Math.Sin(omega);

        double meanObliquity = 23.0 + (26.0 + (21.448 - jc * (46.815 + jc * (0.00059 - jc * 0.001813))) / 60.0) / 60.0;
        double obliquity = meanObliquity + 0.00256 * Math.Cos(omega);

        declination = Math.Asin(Math.Sin(obliquity * Deg) * Math.Sin(apparentLongitude * Deg)) / Deg;

        double y = Math.Tan(obliquity * Deg / 2.0);
        y *= y;
        double l0 = meanLongitude * Deg;
        equationOfTime = 4.0 / Deg * (y * Math.Sin(2 * l0)
                                      - 2 * eccentricity * Math.Sin(m)
                                      + 4 * eccentricity * y * Math.Sin(m) * Math.Cos(2 * l0)
                                      - 0.5 * y * y * Math.Sin(4 * l0)
                                      - 1.25 * eccentricity * eccentricity * Math.Sin(2 * m));
    }

    /// <summary>Atmospheric refraction in degrees for a geometric elevation (NOAA's piecewise fit).</summary>
    static double Refraction(double elevation)
    {
        if (elevation > 85.0) return 0.0;
        double te = Math.Tan(elevation * Deg);
        double arcSeconds;
        if (elevation > 5.0) arcSeconds = 58.1 / te - 0.07 / (te * te * te) + 0.000086 / Math.Pow(te, 5);
        else if (elevation > -0.575)
            arcSeconds = 1735.0 + elevation * (-518.2 + elevation * (103.4 + elevation * (-12.79 + elevation * 0.711)));
        else arcSeconds = -20.772 / te;
        return arcSeconds / 3600.0;
    }

    static double Mod(double value, double modulus) => ((value % modulus) + modulus) % modulus;
    static double Clamp(double value, double min, double max) => value < min ? min : value > max ? max : value;
}
