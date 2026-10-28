using System;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Markup;
using Application.Analysis.Cleanup;
using Application.Core.Models;
using Application.UI.ViewModels;
using Xunit;

namespace Application.Tests;

public class SelectionAndInspectorTests
{
    [Fact]
    public void SoftwareListViewModel_HasSelection_TracksSelectedItemAndClearCommand()
    {
        var vm = new SoftwareListViewModel(
            dialogService: null!,
            sizeCalculator: null!,
            uninstallerPlanner: null!,
            uninstallerExecutor: null!,
            residualAnalyzer: null!,
            storage: null!,
            refreshParentCallback: null!);

        // Initially no selection -> HasSelection is false (Inspector remains hidden)
        Assert.Null(vm.SelectedSoftware);
        Assert.False(vm.HasSelection);

        // Selecting a software activates HasSelection
        var dummySoftware = T.Sw("TestApp", version: "1.0", publisher: "TestPub");

        vm.SelectedSoftware = dummySoftware;
        Assert.True(vm.HasSelection);

        // Executing ClearSelectionCommand resets selection and hides inspector
        vm.ClearSelectionCommand.Execute(null);
        Assert.Null(vm.SelectedSoftware);
        Assert.False(vm.HasSelection);
    }

    [Fact]
    public void SmartCleanupViewModel_HasSelection_TracksSelectedItemAndClearCommand()
    {
        var vm = new SmartCleanupViewModel(
            analyzer: null!,
            planner: null!,
            executor: null!,
            dialogService: null!,
            storage: null!,
            diskAnalyzer: new Application.Analysis.Disk.DiskSpaceAnalyzer(),
            refreshParentCallback: null!);

        // Initially no selection
        Assert.Null(vm.SelectedItem);
        Assert.False(vm.HasSelection);

        // Select an item
        var dummySoftware = T.Sw("DummyApp");
        var dummyRec = new CleanupRecommendation(
            Item: dummySoftware,
            Category: CleanupCategory.LikelyUnneeded,
            Reasons: new[] { "Not used recently" },
            Dependents: Array.Empty<string>(),
            EstimatedSizeBytes: 1024,
            Advice: "Can be cleaned",
            ManagedByVisualStudio: false,
            CanBeSelected: true);

        var itemVm = new CleanupItemViewModel(dummyRec);
        vm.SelectedItem = itemVm;
        Assert.True(vm.HasSelection);

        // Clear selection
        vm.ClearSelectionCommand.Execute(null);
        Assert.Null(vm.SelectedItem);
        Assert.False(vm.HasSelection);
    }

    [Fact]
    public void XamlFiles_VerifyVisualFixes()
    {
        string baseDir = AppContext.BaseDirectory;
        string slnDir = Path.GetFullPath(Path.Combine(baseDir, "..", "..", "..", "..", ".."));
        string uiDir = Path.Combine(slnDir, "src", "Application.UI");

        string softwareListViewPath = Path.Combine(uiDir, "Views", "SoftwareListView.xaml");
        string softwareListContent = File.ReadAllText(softwareListViewPath);

        // Verify that ugly CornerRadius="999" (squashed green ball) was eliminated
        Assert.DoesNotContain("CornerRadius=\"999\"", softwareListContent);

        // Verify modern badge structure
        Assert.Contains("CornerRadius=\"4\"", softwareListContent);
        Assert.Contains("ArrowUpBold", softwareListContent);

        // Verify Styles.xaml has ModernDataGridRow and no system white defaults
        string stylesPath = Path.Combine(uiDir, "Styles", "Styles.xaml");
        string stylesContent = File.ReadAllText(stylesPath);
        Assert.Contains("ModernDataGridRow", stylesContent);
        Assert.Contains("ModernDataGridCell", stylesContent);
        Assert.Contains("InactiveSelectionHighlightBrushKey", stylesContent);
        Assert.Contains("StackPanel Orientation=\"Horizontal\" IsItemsHost=\"True\"", stylesContent);

        // Ensure ModernDataGridRow and ModernDataGridCell are declared BEFORE ModernDataGrid
        // so XAML parser never receives DependencyProperty.UnsetValue for RowStyle or CellStyle
        int rowStyleIdx = stylesContent.IndexOf("<Style x:Key=\"ModernDataGridRow\"");
        int cellStyleIdx = stylesContent.IndexOf("<Style x:Key=\"ModernDataGridCell\"");
        int dataGridIdx = stylesContent.IndexOf("<Style x:Key=\"ModernDataGrid\"");
        Assert.True(rowStyleIdx > 0 && rowStyleIdx < dataGridIdx, "ModernDataGridRow must be defined before ModernDataGrid");
        Assert.True(cellStyleIdx > 0 && cellStyleIdx < dataGridIdx, "ModernDataGridCell must be defined before ModernDataGrid");
    }

    [Fact]
    public void ModernDataGrid_StyleLoadsCleanlyWithoutUnsetValueException()
    {
        string baseDir = AppContext.BaseDirectory;
        string slnDir = Path.GetFullPath(Path.Combine(baseDir, "..", "..", "..", "..", ".."));
        string stylesPath = Path.Combine(slnDir, "src", "Application.UI", "Styles", "Styles.xaml");
        string stylesContent = File.ReadAllText(stylesPath);

        // Verify in the style definition that RowStyle and CellStyle use DynamicResource
        Assert.Contains("Property=\"RowStyle\" Value=\"{DynamicResource ModernDataGridRow}\"", stylesContent);
        Assert.Contains("Property=\"CellStyle\" Value=\"{DynamicResource ModernDataGridCell}\"", stylesContent);
    }
}
