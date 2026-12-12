namespace Galaxy.Tests;

public class Twins3DTests
{
    [Fact]
    public void TwinName_OnlyExactSuffix()
    {
        Assert.True(Twins3D.IsTwinName("AsteroidClusterNew 3D", out var o));
        Assert.Equal("AsteroidClusterNew", o);
        foreach (var name in new[] { "AsteroidClusterNew 3d", "AsteroidClusterNew3D", " 3D", "X 3D 3D", "", null })
            Assert.False(Twins3D.IsTwinName(name, out _), name);
        Assert.Equal("X 3D", Twins3D.TwinName("X"));
    }

    [Theory]
    [InlineData("AsteroidClusterNew-VisOnly", true)]
    [InlineData("AsteroidCluster Particles", true)]
    [InlineData("Region", true)]
    [InlineData("Explore Asteroid Targetable", true)]
    [InlineData("Ship_Derelict_Debris_mas Skybox", true)]
    [InlineData("Mission01_asteroidFieldScanTarget", true)]
    [InlineData("AsteroidFieldGenerator_Large", false)]
    [InlineData("RegionX", false)]
    public void Eligible_ExcludedAndSpherical_NoTwin(string name, bool excluded) => Assert.Equal(excluded, Twins3D.Excluded(name));

    [Fact]
    public void Ball_ThickDisc_KeepsFullSize()
    {
        var b = Twins3D.BallFor(100, 50, 10);
        Assert.Equal(100, b.Radius, 9);
        Assert.Equal(27, b.Count);
    }

    [Fact]
    public void Ball_ThinDisc_ShrinksAndCapsRocks()
    {
        var b = Twins3D.BallFor(1200, 20, 100);
        Assert.Equal(300, b.Count);
        // As dense would be cbrt(3·3·1200²·20/4) ≈ 401.7; half the disc's radius is the floor.
        Assert.Equal(600, b.Radius, 9);
    }

    [Fact]
    public void Ball_VeryThinDisc_NoSmallerThanHalf()
    {
        // ColumnFieldGenerator_1800x400: 1800 across, about 1 high; a ball as dense would be about 190, a clump.
        var b = Twins3D.BallFor(1800, 1, 100);
        Assert.Equal(900, b.Radius, 9);
        Assert.Equal(300, b.Count);
    }

    [Fact]
    public void Ball_ZeroHeight_StillABall()
    {
        var b = Twins3D.BallFor(1200, 0, 0);
        Assert.True(b.Radius > 0 && !double.IsInfinity(b.Radius) && !double.IsNaN(b.Radius));
        Assert.True(b.Count >= 1);
    }

    [Fact]
    public void Flat_Threshold()
    {
        Assert.True(Twins3D.IsFlat(100, 24));
        Assert.False(Twins3D.IsFlat(100, 25));
        Assert.False(Twins3D.IsFlat(0, 0));
    }

    [Fact]
    public void Spread_DirectChildren()
    {
        var s = Twins3D.SpreadOf(new List<double[]> { new double[] { 3, 1, 4 }, new double[] { 0, -2, 0 } });
        Assert.Equal(5, s.Horizontal, 9);
        Assert.Equal(2, s.Vertical, 9);
    }

    [Fact]
    public void Scatter_FixedSeed_GoldenValues()
    {
        var at = new List<double[]> { new double[] { 30, 0, 40 }, new double[] { 10, 0, 0 } };
        var a = Twins3D.Scatter("AsteroidClusterNew", at);
        var b = Twins3D.Scatter("AsteroidClusterNew", at);
        Assert.Equal(2, a.Length);
        for (int i = 0; i < a.Length; i++)
        {
            Assert.InRange(a[i].Y, -50, 50);
            Assert.InRange(a[i].TiltX, -90, 90);
            Assert.InRange(a[i].TiltZ, -90, 90);
            Assert.Equal(a[i].Y, b[i].Y);
            Assert.Equal(a[i].TiltX, b[i].TiltX);
            Assert.Equal(a[i].TiltZ, b[i].TiltZ);
        }
        // FNV-1a of the UTF-8 name seeds xorshift32; the first draw is the first piece's height.
        Assert.Equal(-32.69333445932716, a[0].Y, 9);
    }
}

public class Twins3DClusterNameTests
{
    [Theory]
    [InlineData("AsteroidCluster Thin", true)]
    [InlineData("AsteroidClusterColumns", true)]
    [InlineData("VerteronCluster Thin", true)]
    [InlineData("Debris - SpaceStation 03", true)]
    [InlineData("TothPrimaryStar_NoLight", false)]
    [InlineData("Ship - Freighter A", false)]
    [InlineData("PlanetChunks", false)]
    [InlineData("Prop - SubspaceRelayStation", false)]
    public void ClusterName_RocksAndDebrisOnly(string name, bool cluster) => Assert.Equal(cluster, Twins3D.MayBeCluster(name));
}
