using NUnit.Framework;
using UnityEngine;

public class MedianBarrierTests
{
    static OSMWay Way(string highway, int lanes, bool oneWay)
    {
        var way = new OSMWay { id = 1 };
        way.tags["highway"] = highway;
        way.tags["lanes"] = lanes.ToString();
        if (oneWay) way.tags["oneway"] = "yes";
        return way;
    }

    [Test]
    public void MedianBarrier_IsLimitedToArterialsWithRoomForIt()
    {
        Assert.That(Way("primary", 4, false).ShouldGenerateMedianBarrier(), Is.True,
            "a four-lane two-way primary has a real median");
        Assert.That(Way("trunk", 2, false).ShouldGenerateMedianBarrier(), Is.False,
            "a two-lane two-way road would put the block against both flows");
        Assert.That(Way("primary", 2, true).ShouldGenerateMedianBarrier(), Is.True,
            "a multi-lane one-way carriageway keeps its outer safety barrier");
        Assert.That(Way("residential", 4, true).ShouldGenerateMedianBarrier(), Is.False,
            "minor streets do not get motorway furniture");
        Assert.That(Way("motorway", 3, true).ShouldGenerateMedianBarrier(), Is.True);
    }

    [Test]
    public void MedianBarrier_MeasuresImportedAxisFootprintAndGroundOffset()
    {
        var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
        try
        {
            cube.transform.position = Vector3.zero;
            cube.transform.rotation = Quaternion.identity;
            cube.transform.localScale = new Vector3(2.4f, .88f, .53f);

            MedianBarrierStyle style = MedianBarrierStyle.Measure(cube);
            Assert.That(style.length, Is.EqualTo(2.4f).Within(.02f));
            Assert.That(style.height, Is.EqualTo(.88f).Within(.02f));
            Assert.That(style.bottomOffset, Is.EqualTo(.44f).Within(.02f),
                "the pivot is in the middle of the block, so the bottom must be lifted to the tarmac");
            Assert.That(Quaternion.Angle(style.axisRotation, Quaternion.Euler(0f, 90f, 0f)),
                Is.LessThan(.1f), "the X-long barrier must be turned onto the travel axis");
        }
        finally
        {
            Object.DestroyImmediate(cube);
        }
    }

    [Test]
    public void MedianBarrier_PacksPiecesAtModelLengthAndStaysOffTwoWayCentre()
    {
        var style = new MedianBarrierStyle { length = 2.4f };
        Assert.That(style.EffectiveSpacing(4.5f), Is.LessThanOrEqualTo(style.length),
            "configured spacing is a maximum, not a gap generator");
        Assert.That(style.EffectiveSpacing(.2f), Is.GreaterThanOrEqualTo(.35f));

        Assert.That(MedianBarrierStyle.LateralOffset(true, true, 0, 14f), Is.EqualTo(0f),
            "a two-way ribbon's median is its centre line");
        float offset = MedianBarrierStyle.LateralOffset(false, false, 1, 14f);
        Assert.That(Mathf.Abs(offset), Is.EqualTo(7.35f).Within(.01f),
            "a one-way carriageway keeps the barrier just beyond its outer edge");
    }

    [Test]
    public void MedianBarrier_AppliesATexturedConcreteSurfaceToBareRenderers()
    {
        var style = new MedianBarrierStyle();
        var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
        try
        {
            style.ApplyAppearance(cube);
            var renderer = cube.GetComponent<Renderer>();
            Assert.That(renderer.sharedMaterial, Is.Not.Null);
            Assert.That(renderer.sharedMaterial.mainTexture, Is.Not.Null,
                "the imported FBX arrives without a resolved albedo; the fallback must still read as concrete");
        }
        finally
        {
            Object.DestroyImmediate(cube);
        }
    }
}
