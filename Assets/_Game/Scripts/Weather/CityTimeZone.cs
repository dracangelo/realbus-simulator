using System;
using System.Collections.Generic;

/// <summary>
/// The clock a city actually keeps: its standard UTC offset and its daylight-saving
/// rule.
///
/// The sun needs this to turn the in-game clock into a real moment. Without it, a
/// sun computed for London would set at 20:21 in June instead of 21:21, because the
/// UK clock runs an hour ahead of the sun all summer.
///
/// This does not ask the operating system. <see cref="TimeZoneInfo"/> takes IANA
/// names on Linux, macOS and Android but Windows names on Windows, so a lookup that
/// works in one build silently fails in another. Offsets and the handful of
/// daylight-saving rules the shipped cities need are written down here instead:
/// shipped cities by name, any other city by its country, and anything else by its
/// longitude, which is never more than an hour or so out.
/// </summary>
public static class CityTimeZone
{
    public enum DstRule
    {
        None,
        /// <summary>EU and UK: last Sunday of March to last Sunday of October.</summary>
        Europe,
        /// <summary>US and Canada: second Sunday of March to first Sunday of November.</summary>
        NorthAmerica,
        /// <summary>NSW, Victoria, ACT, Tasmania: first Sunday of October to first Sunday of April.</summary>
        SouthEastAustralia,
        /// <summary>Last Sunday of September to first Sunday of April.</summary>
        NewZealand,
        /// <summary>Reinstated 2023: last Friday of April to last Thursday of October.</summary>
        Egypt,
    }

    public readonly struct Zone
    {
        public readonly double standardOffsetHours;
        public readonly DstRule dst;
        /// <summary>Where the zone came from: "city", "country" or "longitude".</summary>
        public readonly string source;

        public Zone(double standardOffsetHours, DstRule dst, string source = "city")
        {
            this.standardOffsetHours = standardOffsetHours;
            this.dst = dst;
            this.source = source;
        }

        /// <summary>UTC offset in hours on a local date, daylight saving included.</summary>
        public double OffsetOn(DateTime localDate)
            => standardOffsetHours + (IsDaylightSaving(dst, localDate) ? 1.0 : 0.0);
    }

    // Shipped cities, by name. A city in a country with one zone does not need an
    // entry here (the country table covers it), but every city is listed so the table
    // reads as the source of truth for the world the game ships with.
    static readonly Dictionary<string, Zone> Cities = new Dictionary<string, Zone>(StringComparer.OrdinalIgnoreCase)
    {
        { "Nairobi", new Zone(3, DstRule.None) },
        { "Mombasa", new Zone(3, DstRule.None) },
        { "Kisumu", new Zone(3, DstRule.None) },
        { "Nakuru", new Zone(3, DstRule.None) },
        { "Dar es Salaam", new Zone(3, DstRule.None) },
        { "Kampala", new Zone(3, DstRule.None) },
        { "Kigali", new Zone(2, DstRule.None) },
        { "Cairo", new Zone(2, DstRule.Egypt) },
        { "Cape Town", new Zone(2, DstRule.None) },
        { "London", new Zone(0, DstRule.Europe) },
        { "Amsterdam", new Zone(1, DstRule.Europe) },
        { "Berlin", new Zone(1, DstRule.Europe) },
        { "Frankfurt", new Zone(1, DstRule.Europe) },
        { "Hamburg", new Zone(1, DstRule.Europe) },
        { "Munich", new Zone(1, DstRule.Europe) },
        { "Paris", new Zone(1, DstRule.Europe) },
        { "Madrid", new Zone(1, DstRule.Europe) },
        { "Delhi", new Zone(5.5, DstRule.None) },
        { "Mumbai", new Zone(5.5, DstRule.None) },
        { "Dhaka", new Zone(6, DstRule.None) },
        { "Tokyo", new Zone(9, DstRule.None) },
        { "Osaka", new Zone(9, DstRule.None) },
        { "Nagoya", new Zone(9, DstRule.None) },
        { "Sapporo", new Zone(9, DstRule.None) },
        { "Sydney", new Zone(10, DstRule.SouthEastAustralia) },
        { "Melbourne", new Zone(10, DstRule.SouthEastAustralia) },
        { "Brisbane", new Zone(10, DstRule.None) },
        { "Perth", new Zone(8, DstRule.None) },
        { "Auckland", new Zone(12, DstRule.NewZealand) },
        { "New York", new Zone(-5, DstRule.NorthAmerica) },
        { "Toronto", new Zone(-5, DstRule.NorthAmerica) },
        { "Chicago", new Zone(-6, DstRule.NorthAmerica) },
        { "Dallas", new Zone(-6, DstRule.NorthAmerica) },
        { "Seattle", new Zone(-8, DstRule.NorthAmerica) },
        { "Mexico City", new Zone(-6, DstRule.None) },
        { "Sao Paulo", new Zone(-3, DstRule.None) },
    };

    // Countries that keep one clock everywhere, by ISO code. Countries spanning several
    // zones (US, CA, AU, BR, RU, MX...) are left out on purpose: for an unlisted city
    // there, longitude is a better guess than one national offset.
    static readonly Dictionary<string, Zone> Countries = new Dictionary<string, Zone>(StringComparer.OrdinalIgnoreCase)
    {
        { "KE", new Zone(3, DstRule.None, "country") },
        { "TZ", new Zone(3, DstRule.None, "country") },
        { "UG", new Zone(3, DstRule.None, "country") },
        { "ET", new Zone(3, DstRule.None, "country") },
        { "RW", new Zone(2, DstRule.None, "country") },
        { "ZA", new Zone(2, DstRule.None, "country") },
        { "EG", new Zone(2, DstRule.Egypt, "country") },
        { "NG", new Zone(1, DstRule.None, "country") },
        { "GH", new Zone(0, DstRule.None, "country") },
        { "GB", new Zone(0, DstRule.Europe, "country") },
        { "UK", new Zone(0, DstRule.Europe, "country") },
        { "IE", new Zone(0, DstRule.Europe, "country") },
        { "PT", new Zone(0, DstRule.Europe, "country") },
        { "FR", new Zone(1, DstRule.Europe, "country") },
        { "DE", new Zone(1, DstRule.Europe, "country") },
        { "NL", new Zone(1, DstRule.Europe, "country") },
        { "BE", new Zone(1, DstRule.Europe, "country") },
        { "ES", new Zone(1, DstRule.Europe, "country") },
        { "IT", new Zone(1, DstRule.Europe, "country") },
        { "AT", new Zone(1, DstRule.Europe, "country") },
        { "CH", new Zone(1, DstRule.Europe, "country") },
        { "PL", new Zone(1, DstRule.Europe, "country") },
        { "SE", new Zone(1, DstRule.Europe, "country") },
        { "NO", new Zone(1, DstRule.Europe, "country") },
        { "DK", new Zone(1, DstRule.Europe, "country") },
        { "CZ", new Zone(1, DstRule.Europe, "country") },
        { "FI", new Zone(2, DstRule.Europe, "country") },
        { "GR", new Zone(2, DstRule.Europe, "country") },
        { "TR", new Zone(3, DstRule.None, "country") },
        { "IN", new Zone(5.5, DstRule.None, "country") },
        { "BD", new Zone(6, DstRule.None, "country") },
        { "TH", new Zone(7, DstRule.None, "country") },
        { "SG", new Zone(8, DstRule.None, "country") },
        { "CN", new Zone(8, DstRule.None, "country") },
        { "KR", new Zone(9, DstRule.None, "country") },
        { "JP", new Zone(9, DstRule.None, "country") },
        { "NZ", new Zone(12, DstRule.NewZealand, "country") },
        { "AR", new Zone(-3, DstRule.None, "country") },
        { "CO", new Zone(-5, DstRule.None, "country") },
    };

    /// <summary>
    /// The zone for a city: its own entry, else its country's, else the nearest whole
    /// hour to its longitude (no daylight saving).
    /// </summary>
    public static Zone Resolve(string cityName, string countryCode, double longitude)
    {
        if (!string.IsNullOrWhiteSpace(cityName) && Cities.TryGetValue(cityName.Trim(), out Zone city)) return city;
        if (!string.IsNullOrWhiteSpace(countryCode) && Countries.TryGetValue(countryCode.Trim(), out Zone country)) return country;
        return new Zone(Math.Round(longitude / 15.0), DstRule.None, "longitude");
    }

    /// <summary>
    /// Whether daylight saving is in force on a local date. Transitions are taken at
    /// the start of the change day: the hour of the switch does not matter to a
    /// sunrise that is hours away from it.
    /// </summary>
    public static bool IsDaylightSaving(DstRule rule, DateTime localDate)
    {
        DateTime d = localDate.Date;
        int y = d.Year;
        switch (rule)
        {
            case DstRule.Europe:
                return d >= LastWeekday(y, 3, DayOfWeek.Sunday) && d < LastWeekday(y, 10, DayOfWeek.Sunday);
            case DstRule.NorthAmerica:
                return d >= NthWeekday(y, 3, DayOfWeek.Sunday, 2) && d < NthWeekday(y, 11, DayOfWeek.Sunday, 1);
            case DstRule.SouthEastAustralia:
                // Southern summer: on from October, off from April.
                return d >= NthWeekday(y, 10, DayOfWeek.Sunday, 1) || d < NthWeekday(y, 4, DayOfWeek.Sunday, 1);
            case DstRule.NewZealand:
                return d >= LastWeekday(y, 9, DayOfWeek.Sunday) || d < NthWeekday(y, 4, DayOfWeek.Sunday, 1);
            case DstRule.Egypt:
                return y >= 2023 && d >= LastWeekday(y, 4, DayOfWeek.Friday) && d <= LastWeekday(y, 10, DayOfWeek.Thursday);
            default:
                return false;
        }
    }

    static DateTime NthWeekday(int year, int month, DayOfWeek day, int n)
    {
        var first = new DateTime(year, month, 1);
        int shift = ((int)day - (int)first.DayOfWeek + 7) % 7;
        return first.AddDays(shift + 7 * (n - 1));
    }

    static DateTime LastWeekday(int year, int month, DayOfWeek day)
    {
        var last = new DateTime(year, month, DateTime.DaysInMonth(year, month));
        int shift = ((int)last.DayOfWeek - (int)day + 7) % 7;
        return last.AddDays(-shift);
    }
}
