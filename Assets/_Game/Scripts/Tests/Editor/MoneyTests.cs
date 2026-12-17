using System.Reflection;
using NUnit.Framework;
using UnityEngine;

/// <summary>
/// Covers money shown in the local currency: the standard fare reads as each
/// country's real bus fare, larger sums keep the same proportions, shillings are
/// written exactly as before, and the currency follows the country being played.
/// </summary>
public class MoneyTests
{
    [TestCase("KE", "KES 50")]
    [TestCase("GB", "£1.75")]
    [TestCase("JP", "¥210")]
    [TestCase("DE", "€3.50")]
    [TestCase("FR", "€2.00")]
    [TestCase("US", "$2.75")]
    [TestCase("IN", "₹20")]
    [TestCase("AU", "A$4.00")]
    [TestCase("BR", "R$5.00")]
    [TestCase("TZ", "TZS 600")]
    public void Money_TheStandardFareReadsAsTheLocalBusFare(string country, string expected)
        => Assert.That(Money.Format(Money.ReferenceFareKES, Money.ForCountry(country)), Is.EqualTo(expected));

    [Test]
    public void Money_ShillingsAreWrittenExactlyAsBefore()
    {
        var kes = Money.KenyanShilling;
        Assert.That(Money.Format(5000, kes), Is.EqualTo("KES 5,000"));
        Assert.That(Money.Format(254000, kes), Is.EqualTo("KES 254,000"));
        Assert.That(Money.Format(610.4, kes), Is.EqualTo("KES 610"));
        Assert.That(Money.Format(50), Is.EqualTo("KES 50"), "with no country chosen the game still reads in shillings");
    }

    [Test]
    public void Money_LargeSumsDropThePenceAndKeepTheirProportions()
    {
        var gbp = Money.ForCountry("GB");
        Assert.That(Money.Format(254000, gbp), Is.EqualTo("£8,890"), "a career balance has no pence");
        Assert.That(Money.Format(610, gbp), Is.EqualTo("£21.35"), "a service bill keeps them");

        // A settlement line still adds up once it is converted.
        Assert.That(Money.Format(5000, gbp), Is.EqualTo("£175.00"));
        Assert.That(Money.Format(1300, gbp), Is.EqualTo("£45.50"));
        Assert.That(Money.Format(6300, gbp), Is.EqualTo("£220.50"));

        Assert.That(Money.Format(254000, Money.ForCountry("JP")), Is.EqualTo("¥1,066,800"));
    }

    [Test]
    public void Money_NegativeAmountsAndRoundingToZero()
    {
        var gbp = Money.ForCountry("GB");
        Assert.That(Money.Format(-50, gbp), Is.EqualTo("-£1.75"));
        Assert.That(Money.Format(-0.0001, gbp), Is.EqualTo("£0.00"), "no minus sign on an amount that rounds to nothing");
    }

    [Test]
    public void Money_CountryCodesResolveWhateverWayTheyAreWritten()
    {
        Assert.That(Money.ForCountry("KEN").code, Is.EqualTo("KES"), "one shipped country asset uses a three-letter code");
        Assert.That(Money.ForCountry("ken").code, Is.EqualTo("KES"));
        Assert.That(Money.ForCountry(" gb ").code, Is.EqualTo("GBP"));
        Assert.That(Money.ForCountry("ZZ").code, Is.EqualTo("KES"), "an unknown country keeps shillings");
        Assert.That(Money.ForCountry(null).code, Is.EqualTo("KES"));
    }

    [Test]
    public void Money_EveryShippedCountryHasItsOwnCurrency()
    {
        string[] shipped = { "TZ", "UG", "RW", "EG", "ZA", "GB", "NL", "DE", "FR", "ES", "IN", "BD", "JP", "AU", "NZ", "US", "CA", "MX", "BR" };
        foreach (string country in shipped)
        {
            var currency = Money.ForCountry(country);
            Assert.That(currency.code, Is.Not.EqualTo("KES"), $"{country} must not be priced in shillings");
            Assert.That(currency.localFare, Is.GreaterThan(0), $"{country} needs a fare level");
        }
    }

    [Test]
    public void Money_FollowsTheCountryPickedInTheMenus()
    {
        var go = new GameObject("MoneyTestState");
        var state = go.AddComponent<GameState>();
        var country = ScriptableObject.CreateInstance<CountryDefinition>();
        country.countryCode = "JP";
        SetInstance(typeof(GameState), state);
        try
        {
            state.selectedCountry = country;
            Assert.That(Money.Active.code, Is.EqualTo("JPY"));
            Assert.That(Money.Format(100), Is.EqualTo("¥420"));
            state.selectedCountry = null;
            Assert.That(Money.Active.code, Is.EqualTo("KES"));
        }
        finally
        {
            SetInstance(typeof(GameState), null);
            Object.DestroyImmediate(country);
            Object.DestroyImmediate(go);
        }
    }

    static void SetInstance(System.Type type, object value)
    {
        var field = type.GetField("<Instance>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic);
        field?.SetValue(null, value);
    }
}
