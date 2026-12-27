using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Enhanced_Handbook;
using HarmonyLib;
using Vintagestory.GameContent;
using Xunit;

namespace Enhanced_Handbook.Tests;

public sealed class HandbookButtonLayoutTests
{
    private static MethodInfo PatchMethod(string name)
    {
        return typeof(Handbook_CategoriesModSystem).Assembly
            .GetType("Enhanced_Handbook.HandbookCategoryPatches", throwOnError: true)!
            .GetMethod(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)!;
    }

    private static double[] Positions(double[] widths, double minLeft)
    {
        return (double[])PatchMethod("GetButtonRowPositions").Invoke(null, new object[] { widths, 460.0, 10.0, minLeft, 30.0 })!;
    }

    [Fact]
    public void RowEndsAtRightEdgeWithEqualGaps()
    {
        Assert.Equal(new[] { 170.0, 250.0, 360.0 }, Positions(new[] { 70.0, 100.0, 100.0 }, minLeft: 80.0));
    }

    [Fact]
    public void RowMovesRightToClearTheTitleButOnlyAsFarAsAllowed()
    {
        Assert.Equal(185.0, Positions(new[] { 70.0, 100.0, 100.0 }, minLeft: 185.0)[0]);
        Assert.Equal(200.0, Positions(new[] { 70.0, 100.0, 100.0 }, minLeft: 400.0)[0]);
    }

    [Fact]
    public void CloseLabelIsSwappedInTheRealOverviewMethod()
    {
        MethodInfo original = AccessTools.Method(typeof(GuiDialogHandbook), "initOverviewGui");
        List<CodeInstruction> instructions = PatchProcessor.GetOriginalInstructions(original);
        Assert.Single(Labels(instructions), label => label == "Close Handbook");

        var patched = ((IEnumerable<CodeInstruction>)PatchMethod("ShortCloseLabelTranspiler").Invoke(null, new object[] { instructions })!).ToList();

        Assert.DoesNotContain("Close Handbook", Labels(patched));
        Assert.Single(Labels(patched), label => label == "general-close");
    }

    private static IEnumerable<string> Labels(IEnumerable<CodeInstruction> instructions)
    {
        return instructions.Where(i => i.opcode == OpCodes.Ldstr).Select(i => (string)i.operand).ToList();
    }
}
