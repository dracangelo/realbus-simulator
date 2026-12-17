using System;
using System.Collections.Generic;
using System.Globalization;

/// <summary>
/// Shows money in the currency of the country being driven in.
///
/// Every price used to read "KES": a ticket in London, a service bill in Tokyo, the
/// career balance in Paris. The game's accounts are still kept in one unit (the
/// Kenyan shilling the economy was balanced in, so every field named ...KES and
/// every save file is unchanged); only what the player reads changes.
///
/// The conversion is a price level, not an exchange rate. Each country's rate is
/// set so the game's standard fare (<see cref="ReferenceFareKES"/>) shows as that
/// country's real single bus fare - £1.75 in London, ¥210 in Tokyo, €3.50 in
/// Berlin - and everything else scales with it. At market rates a London ticket
/// would read 30p, and real local fares charged at market rates would make a
/// London trip pay six times a Nairobi one; scaling by price level keeps the
/// economy playing the same in every city. The cost is that goods priced the same
/// the world over (diesel) read dearer in rich countries than they really are.
/// </summary>
public static class Money
{
    /// <summary>The standard adult fare every shipped route charges, in the accounting unit.</summary>
    public const float ReferenceFareKES = 50f;

    public readonly struct Currency
    {
        /// <summary>ISO 4217 code.</summary>
        public readonly string code;
        /// <summary>What is written before the amount: a symbol ("£") or a code and space ("KES ").</summary>
        public readonly string prefix;
        /// <summary>Minor-unit digits shown for small amounts: 2 for pence and cents, 0 for yen and shillings.</summary>
        public readonly int decimals;
        /// <summary>A typical single adult bus fare in this currency.</summary>
        public readonly double localFare;

        public Currency(string code, string prefix, int decimals, double localFare)
        {
            this.code = code;
            this.prefix = prefix;
            this.decimals = decimals;
            this.localFare = localFare;
        }

        /// <summary>Local currency units per accounting unit.</summary>
        public double PerKES => localFare / ReferenceFareKES;
    }

    public static readonly Currency KenyanShilling = new Currency("KES", "KES ", 0, 50);

    // Typical single adult bus fares, in the currency's own units. Symbols are used
    // where the game font has the glyph (£ € ¥ ₹ ₩ ₦ and the dollar family); other
    // currencies are written with their code, as the shilling always has been.
    static readonly Dictionary<string, Currency> ByCountry = new Dictionary<string, Currency>(StringComparer.OrdinalIgnoreCase)
    {
        { "KE", KenyanShilling },
        { "TZ", new Currency("TZS", "TZS ", 0, 600) },
        { "UG", new Currency("UGX", "UGX ", 0, 2000) },
        { "RW", new Currency("RWF", "RWF ", 0, 400) },
        { "ET", new Currency("ETB", "ETB ", 0, 10) },
        { "NG", new Currency("NGN", "₦", 0, 300) },
        { "GH", new Currency("GHS", "GHS ", 2, 6) },
        { "EG", new Currency("EGP", "EGP ", 2, 10) },
        { "ZA", new Currency("ZAR", "R", 2, 15) },
        { "GB", new Currency("GBP", "£", 2, 1.75) },
        { "UK", new Currency("GBP", "£", 2, 1.75) },
        { "IE", new Currency("EUR", "€", 2, 2.00) },
        { "FR", new Currency("EUR", "€", 2, 2.00) },
        { "DE", new Currency("EUR", "€", 2, 3.50) },
        { "NL", new Currency("EUR", "€", 2, 3.40) },
        { "BE", new Currency("EUR", "€", 2, 2.60) },
        { "ES", new Currency("EUR", "€", 2, 1.50) },
        { "PT", new Currency("EUR", "€", 2, 2.00) },
        { "IT", new Currency("EUR", "€", 2, 1.80) },
        { "AT", new Currency("EUR", "€", 2, 2.40) },
        { "FI", new Currency("EUR", "€", 2, 3.20) },
        { "GR", new Currency("EUR", "€", 2, 1.20) },
        { "CH", new Currency("CHF", "CHF ", 2, 3.00) },
        { "SE", new Currency("SEK", "SEK ", 0, 42) },
        { "NO", new Currency("NOK", "NOK ", 0, 44) },
        { "DK", new Currency("DKK", "DKK ", 0, 24) },
        { "PL", new Currency("PLN", "PLN ", 2, 4.40) },
        { "CZ", new Currency("CZK", "CZK ", 0, 30) },
        { "TR", new Currency("TRY", "TRY ", 2, 20) },
        { "IN", new Currency("INR", "₹", 0, 20) },
        { "BD", new Currency("BDT", "BDT ", 0, 30) },
        { "TH", new Currency("THB", "THB ", 0, 15) },
        { "SG", new Currency("SGD", "S$", 2, 1.70) },
        { "CN", new Currency("CNY", "CNY ", 2, 2.00) },
        { "KR", new Currency("KRW", "₩", 0, 1500) },
        { "JP", new Currency("JPY", "¥", 0, 210) },
        { "AU", new Currency("AUD", "A$", 2, 4.00) },
        { "NZ", new Currency("NZD", "NZ$", 2, 3.00) },
        { "US", new Currency("USD", "$", 2, 2.75) },
        { "CA", new Currency("CAD", "C$", 2, 3.30) },
        { "MX", new Currency("MXN", "MX$", 2, 7.00) },
        { "BR", new Currency("BRL", "R$", 2, 5.00) },
        { "AR", new Currency("ARS", "ARS ", 0, 400) },
        { "CO", new Currency("COP", "COP ", 0, 3000) },
    };

    // Three-letter country codes some country assets carry.
    static readonly Dictionary<string, string> Alpha3 = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        { "KEN", "KE" }, { "TZA", "TZ" }, { "UGA", "UG" }, { "RWA", "RW" }, { "EGY", "EG" }, { "ZAF", "ZA" },
        { "GBR", "GB" }, { "FRA", "FR" }, { "DEU", "DE" }, { "NLD", "NL" }, { "ESP", "ES" }, { "IND", "IN" },
        { "BGD", "BD" }, { "JPN", "JP" }, { "AUS", "AU" }, { "NZL", "NZ" }, { "USA", "US" }, { "CAN", "CA" },
        { "MEX", "MX" }, { "BRA", "BR" },
    };

    /// <summary>The currency for a country code (ISO alpha-2 or alpha-3); shillings for an unknown one.</summary>
    public static Currency ForCountry(string countryCode)
    {
        string code = (countryCode ?? string.Empty).Trim();
        if (code.Length == 3 && Alpha3.TryGetValue(code, out string alpha2)) code = alpha2;
        return code.Length > 0 && ByCountry.TryGetValue(code, out Currency currency) ? currency : KenyanShilling;
    }

    /// <summary>
    /// The currency of the place being played: the active city's country while
    /// driving, else the country picked in the menus, else shillings.
    /// </summary>
    public static Currency Active => ForCountry(ActiveCountryCode());

    static string ActiveCountryCode()
    {
        if (CityManager.Instance != null && CityManager.Instance.activeCity != null)
        {
            string driving = RoadSpawnResolver.ResolveCountry()?.countryCode;
            if (!string.IsNullOrWhiteSpace(driving)) return driving;
        }
        var state = GameState.Instance;
        if (state != null && state.selectedCountry != null) return state.selectedCountry.countryCode;
        return null;
    }

    /// <summary>An amount in the accounting unit, converted to the local currency.</summary>
    public static double ToLocal(double amountKES, Currency currency) => amountKES * currency.PerKES;

    /// <summary>An amount in the accounting unit, written in the currency of the place being played.</summary>
    public static string Format(double amountKES) => Format(amountKES, Active);

    /// <summary>
    /// An amount in the accounting unit, written in <paramref name="currency"/>:
    /// "KES 2,050", "£1.75", "£8,890", "¥210". Cents are shown below a thousand,
    /// where they still mean something.
    /// </summary>
    public static string Format(double amountKES, Currency currency)
    {
        double local = ToLocal(amountKES, currency);
        bool cents = currency.decimals > 0 && Math.Abs(local) < 1000.0;
        string number = Math.Abs(local).ToString(cents ? "N" + currency.decimals : "N0", CultureInfo.InvariantCulture);
        bool negative = local < 0 && number.Trim('0', '.', ',').Length > 0;
        return (negative ? "-" : string.Empty) + currency.prefix + number;
    }
}
