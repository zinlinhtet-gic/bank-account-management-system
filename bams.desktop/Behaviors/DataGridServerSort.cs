using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using bams.desktop.Models;

namespace bams.desktop.Behaviors;

/// <summary>
/// Hands DataGrid header-sort clicks to a command instead of letting the grid sort its own rows.
/// Needed for server-paged tables: the grid only holds the current page, so sorting it locally would
/// reorder that page only. The command receives a <see cref="TableSortRequest"/> and is expected to
/// reload from the server with that sort applied before paging.
/// Usage: <c>b:DataGridServerSort.Command="{Binding SortCommand}"</c> on the DataGrid.
/// </summary>
public static class DataGridServerSort
{
    public static readonly DependencyProperty CommandProperty = DependencyProperty.RegisterAttached(
        "Command", typeof(ICommand), typeof(DataGridServerSort), new PropertyMetadata(null, OnCommandChanged));

    public static ICommand? GetCommand(DependencyObject element) => (ICommand?)element.GetValue(CommandProperty);
    public static void SetCommand(DependencyObject element, ICommand? value) => element.SetValue(CommandProperty, value);

    // Subscribes when a command is set and unsubscribes when it is cleared.
    private static void OnCommandChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not DataGrid dataGrid)
        {
            return;
        }

        dataGrid.Sorting -= OnSorting;

        if (e.NewValue is not null)
        {
            dataGrid.Sorting += OnSorting;
        }
    }

    // Replaces the grid's in-memory sort: works out the next direction, updates the header arrows,
    // and asks the command to reload sorted data from the server.
    private static void OnSorting(object? sender, DataGridSortingEventArgs e)
    {
        var dataGrid = (DataGrid)sender!;
        var command = GetCommand(dataGrid);
        var sortMemberPath = e.Column.SortMemberPath;

        // Handled stops the grid sorting the current page locally.
        e.Handled = true;

        if (command is null || string.IsNullOrEmpty(sortMemberPath))
        {
            return;
        }

        // Clicking the same header toggles the direction; a new column starts ascending.
        var descending = e.Column.SortDirection == ListSortDirection.Ascending;
        var request = new TableSortRequest(sortMemberPath, descending);

        if (!command.CanExecute(request))
        {
            return;
        }

        foreach (var column in dataGrid.Columns)
        {
            column.SortDirection = null;
        }

        e.Column.SortDirection = descending ? ListSortDirection.Descending : ListSortDirection.Ascending;

        bams.desktop.Utils.DesktopActivityLog.RecordClick(dataGrid, "Sort column");
        command.Execute(request);
    }
}
