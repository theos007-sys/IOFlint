using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;

internal class UsbEventItem
{
	public DateTime Time;
	public string Kind = "";
	public string PortPath = "";
	public string Device = "";
	public string Detail = "";
	public bool IsWarning;
}

internal class EventLogForm : DarkWindow
{
	private readonly List<UsbEventItem> events;
	private readonly DataGridView grid = new DataGridView();

	private bool beepEnabled;
	private readonly Action<bool> onBeepChanged;

	public EventLogForm(List<UsbEventItem> items, bool beepOnDisconnect = false, Action<bool> onBeepToggle = null)
	{
		events = items;
		beepEnabled = beepOnDisconnect;
		onBeepChanged = onBeepToggle;
		Text = "IOFlint   ·   Disconnect & Brownout Event Timeline";
		BackColor = Color.FromArgb(13, 13, 15);
		ForeColor = Color.FromArgb(242, 242, 244);
		ClientSize = new Size(820, 460);
		MinimumSize = new Size(640, 340);
		StartPosition = FormStartPosition.CenterParent;

		Panel top = new Panel { Dock = DockStyle.Top, Height = 48, Padding = new Padding(14, 10, 14, 6) };
		Label title = new Label
		{
			Text = "USB Connection, Disconnect & Brownout Timeline (" + events.Count + " events)",
			ForeColor = Color.FromArgb(242, 242, 244),
			Font = new Font("Segoe UI", 11f, FontStyle.Bold),
			Dock = DockStyle.Left,
			AutoSize = true
		};
		Button exportBtn = new Button
		{
			Text = "Export CSV",
			Width = 96,
			Height = 28,
			Dock = DockStyle.Right,
			FlatStyle = FlatStyle.Flat,
			BackColor = Color.FromArgb(32, 32, 36),
			ForeColor = Color.FromArgb(242, 242, 244),
			Cursor = Cursors.Hand
		};
		exportBtn.FlatAppearance.BorderSize = 0;
		exportBtn.Click += ExportCsv;

		Button beepBtn = new Button
		{
			Text = beepEnabled ? "Disconnect Beep: ON" : "Disconnect Beep: OFF",
			Width = 152,
			Height = 28,
			Dock = DockStyle.Right,
			FlatStyle = FlatStyle.Flat,
			BackColor = beepEnabled ? Color.FromArgb(26, 62, 42) : Color.FromArgb(32, 32, 36),
			ForeColor = beepEnabled ? Color.FromArgb(89, 219, 136) : Color.FromArgb(242, 242, 244),
			Cursor = Cursors.Hand
		};
		beepBtn.FlatAppearance.BorderSize = 0;
		beepBtn.Click += delegate
		{
			beepEnabled = !beepEnabled;
			beepBtn.Text = beepEnabled ? "Disconnect Beep: ON" : "Disconnect Beep: OFF";
			beepBtn.BackColor = beepEnabled ? Color.FromArgb(26, 62, 42) : Color.FromArgb(32, 32, 36);
			beepBtn.ForeColor = beepEnabled ? Color.FromArgb(89, 219, 136) : Color.FromArgb(242, 242, 244);
			onBeepChanged?.Invoke(beepEnabled);
			if (beepEnabled)
			{
				System.Threading.ThreadPool.QueueUserWorkItem(_ => { try { Console.Beep(740, 70); } catch { } });
			}
		};
		Panel spacer = new Panel { Dock = DockStyle.Right, Width = 8 };

		top.Controls.Add(title);
		top.Controls.Add(beepBtn);
		top.Controls.Add(spacer);
		top.Controls.Add(exportBtn);

		grid.Dock = DockStyle.Fill;
		grid.BackgroundColor = Color.FromArgb(13, 13, 15);
		grid.BorderStyle = BorderStyle.None;
		grid.RowHeadersVisible = false;
		grid.ReadOnly = true;
		grid.AllowUserToAddRows = false;
		grid.AllowUserToDeleteRows = false;
		grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
		grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
		grid.EnableHeadersVisualStyles = false;
		grid.GridColor = Color.FromArgb(25, 25, 30);
		grid.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(26, 26, 32);
		grid.ColumnHeadersDefaultCellStyle.ForeColor = Color.FromArgb(170, 175, 185);
		grid.ColumnHeadersDefaultCellStyle.Font = new Font("Segoe UI", 9f, FontStyle.Bold);
		grid.DefaultCellStyle.BackColor = Color.FromArgb(20, 20, 22);
		grid.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(24, 24, 28);
		grid.DefaultCellStyle.ForeColor = Color.FromArgb(242, 242, 244);
		grid.DefaultCellStyle.SelectionBackColor = Color.FromArgb(38, 60, 74);
		grid.RowTemplate.Height = 30;
		Theme(grid);

		grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Time", FillWeight = 16 });
		grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Event", FillWeight = 16 });
		grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Port", FillWeight = 12 });
		grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Device", FillWeight = 28 });
		grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Details", FillWeight = 28 });

		foreach (UsbEventItem ev in events.AsEnumerable().Reverse())
		{
			int idx = grid.Rows.Add(ev.Time.ToString("hh:mm:ss.fff tt"), ev.Kind, ev.PortPath, ev.Device, ev.Detail);
			if (ev.IsWarning)
			{
				grid.Rows[idx].Cells[1].Style.ForeColor = Color.FromArgb(255, 182, 46);
				grid.Rows[idx].Cells[4].Style.ForeColor = Color.FromArgb(255, 182, 46);
			}
			else if (ev.Kind == "Arrived")
			{
				grid.Rows[idx].Cells[1].Style.ForeColor = Color.FromArgb(89, 219, 136);
			}
			else if (ev.Kind == "Removed")
			{
				grid.Rows[idx].Cells[1].Style.ForeColor = Color.FromArgb(255, 91, 89);
			}
		}

		Controls.Add(grid);
		Controls.Add(top);
	}

	private void ExportCsv(object sender, EventArgs e)
	{
		using SaveFileDialog sfd = new SaveFileDialog
		{
			FileName = "IOFlint-Events-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".csv",
			Filter = "CSV file|*.csv"
		};
		if (sfd.ShowDialog(this) != DialogResult.OK)
		{
			return;
		}
		StringBuilder sb = new StringBuilder();
		sb.AppendLine("Timestamp,Event,Port,Device,Details");
		foreach (UsbEventItem ev in events)
		{
			sb.AppendLine(string.Format(
				"{0},{1},{2},\"{3}\",\"{4}\"",
				ev.Time.ToString("yyyy-MM-dd HH:mm:ss.fff"),
				ev.Kind,
				ev.PortPath,
				(ev.Device ?? "").Replace("\"", "'"),
				(ev.Detail ?? "").Replace("\"", "'")));
		}
		File.WriteAllText(sfd.FileName, sb.ToString(), Encoding.UTF8);
	}
}
