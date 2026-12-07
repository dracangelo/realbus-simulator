using NUnit.Framework;
using UnityEngine;

public class DispatcherTests
{
    [Test]
    public void RouteKey_IsScopedToCityAndUsesStableRouteId()
    {
        CityDefinition nairobi = ScriptableObject.CreateInstance<CityDefinition>();
        CityDefinition mombasa = ScriptableObject.CreateInstance<CityDefinition>();
        BusRoute route = ScriptableObject.CreateInstance<BusRoute>();
        try
        {
            nairobi.cityCode = "NBO";
            mombasa.cityCode = "MBA";
            route.routeNumber = "LINE-7";
            route.generatedRouteId = "osm-relation-123";

            Assert.AreEqual("NBO::OSM-RELATION-123", DispatcherManager.RouteKey(route, nairobi));
            Assert.AreEqual("MBA::OSM-RELATION-123", DispatcherManager.RouteKey(route, mombasa));
        }
        finally
        {
            Object.DestroyImmediate(route);
            Object.DestroyImmediate(nairobi);
            Object.DestroyImmediate(mombasa);
        }
    }

    [Test]
    public void RouteKey_FallsBackToRouteNumberWhenNoGeneratedIdExists()
    {
        CityDefinition city = ScriptableObject.CreateInstance<CityDefinition>();
        BusRoute route = ScriptableObject.CreateInstance<BusRoute>();
        try
        {
            city.cityCode = "NBO";
            route.generatedRouteId = string.Empty;
            route.routeNumber = "NBO-22";

            Assert.AreEqual("NBO::NBO-22", DispatcherManager.RouteKey(route, city));
        }
        finally
        {
            Object.DestroyImmediate(route);
            Object.DestroyImmediate(city);
        }
    }
}
