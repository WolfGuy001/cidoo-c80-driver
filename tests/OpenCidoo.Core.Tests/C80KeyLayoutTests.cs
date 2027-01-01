using OpenCidoo.Core.Model;

namespace OpenCidoo.Core.Tests;

public class C80KeyLayoutTests
{
    [Theory]
    [InlineData("A", 68, 0x04)]
    [InlineData("a", 68, 0x04)]
    [InlineData("Esc", 0, 0x29)]
    [InlineData("F5", 6, 0x3E)]
    [InlineData("Space", 116, 0x2C)]
    [InlineData("Enter", 80, 0x28)]
    [InlineData("B", 94, 0x05)]
    [InlineData("L-Ctrl", 110, 0xE0)]
    [InlineData("Backspace", 36, 0x2A)]
    [InlineData("CapsLock", 66, 0x39)]
    public void TryResolveKey_KnownPhysicalNames_ReturnIndexAndUsage(string name, int expectedIndex, int expectedUsage)
    {
        Assert.True(C80KeyLayout.TryResolveKey(name, out int index, out int usage));
        Assert.Equal(expectedIndex, index);
        Assert.Equal(expectedUsage, usage);
    }

    [Theory]
    [InlineData("Fn")]
    [InlineData("Knob")]
    [InlineData("NoSuchKey")]
    [InlineData("")]
    public void TryResolveKey_NonStandardOrUnknownNames_ReturnFalse(string name)
    {
        Assert.False(C80KeyLayout.TryResolveKey(name, out _, out _));
    }

    [Fact]
    public void GetName_PhysicalAndSpecialIndices()
    {
        Assert.Equal("A", C80KeyLayout.GetName(68));
        Assert.Equal("Fn", C80KeyLayout.GetName(121));
        Assert.Equal("Knob", C80KeyLayout.GetName(15));
        Assert.Equal("#17", C80KeyLayout.GetName(17));
    }

    [Fact]
    public void Keys_HaveUniqueIndicesAndNamesAndValidUsages()
    {
        Assert.Equal(82, C80KeyLayout.Keys.Count);
        Assert.Equal(80, C80KeyLayout.BindableKeys.Count);
        Assert.Equal(82, C80KeyLayout.Keys.Select(k => k.Index).Distinct().Count());
        Assert.Equal(82, C80KeyLayout.Keys.Select(k => k.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(C80KeyLayout.Keys, k => Assert.InRange(k.Index, 0, C80KeyLayout.KeyCount - 1));
        Assert.All(C80KeyLayout.BindableKeys, k => Assert.InRange(k.HidUsage, 0x04, 0xE7));
        Assert.All(C80KeyLayout.Keys, k =>
        {
            Assert.InRange(k.X, 0, C80KeyLayout.CanvasWidth);
            Assert.InRange(k.Y, 0, C80KeyLayout.CanvasHeight);
            Assert.True(k.Width > 0 && k.Height > 0);
            Assert.True(k.X + k.Width <= C80KeyLayout.CanvasWidth);
            Assert.True(k.Y + k.Height <= C80KeyLayout.CanvasHeight);
        });
        Assert.Contains(C80KeyLayout.Keys, k => k.Index == C80KeyLayout.FnIndex && k.Name == "Fn" && k.HidUsage == -1);
        Assert.Contains(C80KeyLayout.Keys, k => k.Index == C80KeyLayout.KnobIndex && k.Name == "Knob" && k.HidUsage == 0);
    }

    [Fact]
    public void LayoutEntry_RowAndColFollowMatrix()
    {
        Assert.True(C80KeyLayout.TryGetByIndex(68, out KeyLayoutEntry? a));
        Assert.Equal(3, a!.Row);
        Assert.Equal(2, a.Col);
        Assert.Equal(81, a.X);
        Assert.Equal(138.5, a.Y);

        Assert.True(C80KeyLayout.TryGetByIndex(121, out KeyLayoutEntry? fn));
        Assert.Equal("Fn", fn!.Name);
        Assert.False(C80KeyLayout.TryGetByIndex(17, out _));
        Assert.False(C80KeyLayout.TryGetByIndex(132, out _));
    }
}
