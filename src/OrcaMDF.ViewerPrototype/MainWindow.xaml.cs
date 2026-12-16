// PROTOTYPE (branch prototype/wpf-viewer): throwaway code, never merges.
using Microsoft.Win32;
using OrcaMDF.Read;
using OrcaMDF.ViewerPrototype.Model;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace OrcaMDF.ViewerPrototype
{
	public class KindBrushConverter : IValueConverter
	{
		public static Brush For(FieldKind kind) => kind switch
		{
			FieldKind.PageHeader => Brushes.Gainsboro,
			FieldKind.SlotArray => Brushes.Thistle,
			FieldKind.OtherRecord => Brushes.LightGray,
			FieldKind.RecordHeader => Brushes.LightSkyBlue,
			FieldKind.FixedData => Brushes.LightCyan,
			FieldKind.NullBitmap => Brushes.Khaki,
			FieldKind.VarOffsets => Brushes.Wheat,
			FieldKind.VarValue => Brushes.PaleTurquoise,
			FieldKind.Column => Brushes.PaleGreen,
			FieldKind.ColumnProblem => Brushes.LightCoral,
			FieldKind.Selected => Brushes.Orange,
			_ => Brushes.Transparent,
		};

		public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => For((FieldKind)value);
		public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
	}

	public class CellVm
	{
		public string Text { get; init; }
		public string Status { get; init; }
		public Brush Background { get; init; }
	}

	public class RowVm
	{
		public LocatedRow Row { get; init; }
		public string Location => Row.Location.ToString();
		public CellVm[] Cells { get; init; }
	}

	public class ReportLine
	{
		public string Column { get; init; }
		public string Type { get; init; }
		public long Ok { get; init; }
		public long Null { get; init; }
		public long Unreadable { get; init; }
		public long UnsupportedType { get; init; }
		public long LobMissing { get; init; }
	}

	public partial class MainWindow : Window
	{
		private Session session;
		private TableInfo table;
		private TableScan scan;
		private List<RowVm> rows = new();
		private PageView page;
		private string selectedColumn;

		public MainWindow()
		{
			InitializeComponent();
			var args = Environment.GetCommandLineArgs().Skip(1).ToArray();
			if (args.Length > 0)
				Loaded += (s, e) => OpenFiles(args);
		}

		private void Open_Click(object sender, RoutedEventArgs e)
		{
			var dialog = new OpenFileDialog { Filter = "SQL Server data files|*.mdf;*.ndf|All files|*.*", Multiselect = true };
			if (dialog.ShowDialog(this) == true)
				OpenFiles(dialog.FileNames);
		}

		private void OpenFiles(string[] paths)
		{
			session?.Dispose();
			session = Session.Open(paths);
			Title = "OrcaMDF Viewer - PROTOTYPE - " + string.Join(", ", paths);
			Tree.Items.Clear();
			foreach (var t in session.Tables)
			{
				var item = new TreeViewItem { Header = t.Name, Tag = t };
				foreach (var c in t.Columns)
					item.Items.Add(new TreeViewItem { Header = $"{c.Name}  {c.TypeName}{(c.IsNullable ? " null" : "")}", Tag = t });
				Tree.Items.Add(item);
			}
			StatusText.Text = $"{session.Tables.Count} tables. Pick one on the left.";
		}

		private async void Tree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
		{
			if (e.NewValue is not TreeViewItem { Tag: TableInfo t } || t == table)
				return;

			table = t;
			StatusText.Text = $"Reading {t.Name}...";
			var s = session;
			scan = await Task.Run(() => s.Scan(t));
			if (table != t)
				return;

			rows = scan.Rows.Select(r => new RowVm
			{
				Row = r,
				Cells = r.Values.Select(v => new CellVm
				{
					Text = PageView.Show(v),
					Status = v.Status.ToString(),
					Background = v.Status switch
					{
						ValueStatus.Ok => Brushes.Transparent,
						ValueStatus.Null => Brushes.WhiteSmoke,
						_ => Brushes.LightCoral,
					},
				}).ToArray(),
			}).ToList();

			BuildRowColumns();
			ShowRows(rows, null);
			ShowReport();
			StatusText.Text = $"{t.Name}: {scan.RowsRead} rows on {scan.PagesRead} pages, {scan.RowsFailed} failed.";
		}

		private void BuildRowColumns()
		{
			RowsGrid.Columns.Clear();
			RowsGrid.Columns.Add(new DataGridTextColumn { Header = "file:page:slot", Binding = new Binding(nameof(RowVm.Location)) });
			for (int i = 0; i < table.Columns.Count; i++)
			{
				var style = new Style(typeof(DataGridCell));
				style.Setters.Add(new Setter(BackgroundProperty, new Binding($"Cells[{i}].Background")));
				style.Setters.Add(new Setter(ToolTipProperty, new Binding($"Cells[{i}].Status")));
				RowsGrid.Columns.Add(new DataGridTextColumn
				{
					Header = table.Columns[i].Name,
					Binding = new Binding($"Cells[{i}].Text"),
					CellStyle = style,
				});
			}
		}

		private void ShowRows(List<RowVm> shown, string filter)
		{
			RowsGrid.ItemsSource = shown;
			RowsInfo.Text = filter == null
				? $"{shown.Count} rows{(scan.Truncated ? " (only the first rows are kept)" : "")}"
				: $"{shown.Count} rows where {filter}";
			ClearFilter.Visibility = filter == null ? Visibility.Collapsed : Visibility.Visible;
		}

		private void ClearFilter_Click(object sender, RoutedEventArgs e) => ShowRows(rows, null);

		private void ShowReport()
		{
			ReportInfo.Text = $"Pages read {scan.PagesRead}, rows read {scan.RowsRead}, rows failed {scan.RowsFailed}. {TableReport.LogNotApplied}";
			ReportGrid.ItemsSource = table.Columns.Select(c =>
			{
				var n = scan.ValuesPerStatus[c.Name];
				return new ReportLine
				{
					Column = c.Name,
					Type = c.TypeName,
					Ok = n[ValueStatus.Ok],
					Null = n[ValueStatus.Null],
					Unreadable = n[ValueStatus.Unreadable],
					UnsupportedType = n[ValueStatus.UnsupportedType],
					LobMissing = n[ValueStatus.LobMissing],
				};
			}).ToList();
		}

		private void ReportGrid_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
		{
			if (ReportGrid.SelectedItem is not ReportLine line)
				return;
			int i = table.Columns.ToList().FindIndex(c => c.Name == line.Column);
			var shown = rows.Where(r => r.Row.Values[i].Status is not (ValueStatus.Ok or ValueStatus.Null)).ToList();
			ShowRows(shown, $"{line.Column} is not Ok or Null");
			Tabs.SelectedIndex = 0;
		}

		private void RowsGrid_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
		{
			var cell = RowsGrid.CurrentCell;
			if (cell.Item is not RowVm row)
				return;
			int columnIndex = RowsGrid.Columns.IndexOf(cell.Column) - 1;
			selectedColumn = columnIndex >= 0 ? table.Columns[columnIndex].Name : null;
			var loc = row.Row.Location;
			ShowPage(loc.FileID, loc.PageID, loc.Slot);
			Tabs.SelectedItem = PageTab;
		}

		private void ShowPage(short fileID, int pageID, int slot)
		{
			try
			{
				page = session.Page(fileID, pageID);
			}
			catch (Exception ex)
			{
				PageInfo.Text = ex.Message;
				return;
			}

			PageBox.Text = $"{fileID}:{pageID}";
			var h = page.Header;
			PageInfo.Text = $"{h.Type}, {page.Slots.Count} slots, previous {h.PreviousPageFileID}:{h.PreviousPageID}, next {h.NextPageFileID}:{h.NextPageID}";
			HeaderList.ItemsSource = page.HeaderFields();
			SlotList.ItemsSource = page.Slots;
			SlotList.SelectedIndex = slot;
			if (slot < 0)
				ShowRecord(-1);
		}

		private void SlotList_SelectionChanged(object sender, SelectionChangedEventArgs e) => ShowRecord(SlotList.SelectedIndex);

		private void ShowRecord(int slot)
		{
			if (page == null)
				return;

			var fields = page.RecordFields(slot, table).ToList();
			var selected = fields.FirstOrDefault(f => f.Kind is FieldKind.Column or FieldKind.ColumnProblem && selectedColumn != null && f.Label.StartsWith(selectedColumn + " "));
			if (selected != null)
				fields.Add(selected with { Kind = FieldKind.Selected });

			RecordInfo.Text = slot < 0
				? "No record selected."
				: $"Slot {slot}, columns decoded as table {table?.Name ?? "(none)"}" + (selected != null ? $"; orange: {selectedColumn}" : "");
			FieldList.ItemsSource = fields;
			HexList.ItemsSource = page.HexLines(fields);

			var target = selected ?? fields.FirstOrDefault();
			if (target != null)
				ScrollHexTo(target.Start);
		}

		private void FieldList_SelectionChanged(object sender, SelectionChangedEventArgs e)
		{
			if (FieldList.SelectedItem is Field f)
				ScrollHexTo(f.Start);
		}

		private void ScrollHexTo(int offset)
		{
			int line = offset / 16;
			if (HexList.Items.Count > line)
				HexList.ScrollIntoView(HexList.Items[line]);
		}

		private void Go_Click(object sender, RoutedEventArgs e)
		{
			var parts = PageBox.Text.Split(':');
			if (session != null && parts.Length == 2 && short.TryParse(parts[0], out var file) && int.TryParse(parts[1], out var id))
			{
				selectedColumn = null;
				ShowPage(file, id, -1);
			}
		}

		private void Prev_Click(object sender, RoutedEventArgs e)
		{
			if (page?.Header.PreviousPageID > 0)
				ShowPage(page.Header.PreviousPageFileID, page.Header.PreviousPageID, -1);
		}

		private void Next_Click(object sender, RoutedEventArgs e)
		{
			if (page?.Header.NextPageID > 0)
				ShowPage(page.Header.NextPageFileID, page.Header.NextPageID, -1);
		}
	}
}
