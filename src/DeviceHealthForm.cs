using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Management;
using System.Windows.Forms;

internal sealed class DriverSummary
{
	public string PillText = "Drivers: —";
	public bool Warning;
}

internal sealed class UsbDriverRow
{
	public string Name = "";
	public string InstanceId = "";
	public string Provider = "";
	public string Version = "";
	public int ErrorCode;
	public string Status = "OK";
}

internal class DeviceHealthForm : DarkWindow
{
	private readonly DataGridView grid = new DataGridView();
	private readonly Label statusLbl = new Label();
	private readonly List<UsbDriverRow> rows = new List<UsbDriverRow>();

	public DeviceHealthForm()
	{
		Text = "IOFlint   ·   USB Driver Health & Device Reset";
		BackColor = Color.FromArgb(13, 13, 15);
		ForeColor = Color.FromArgb(242, 242, 244);
		ClientSize = new Size(920, 460);
		MinimumSize = new Size(720, 340);
		StartPosition = FormStartPosition.CenterParent;

		Panel top = new Panel { Dock = DockStyle.Top, Height = 50, Padding = new Padding(14, 10, 14, 6) };
		Label title = new Label
		{
			Text = "USB Device Drivers, Error Codes & One-Click Restart",
			ForeColor = Color.FromArgb(242, 242, 244),
			Font = new Font("Segoe UI", 11f, FontStyle.Bold),
			Dock = DockStyle.Left,
			AutoSize = true
		};

		Button restartBtn = new Button
		{
			Text = "Restart Selected",
			Width = 128,
			Height = 28,
			Dock = DockStyle.Right,
			FlatStyle = FlatStyle.Flat,
			BackColor = Color.FromArgb(46, 36, 20),
			ForeColor = Color.FromArgb(255, 182, 46),
			Font = new Font("Segoe UI", 9f, FontStyle.Bold),
			Cursor = Cursors.Hand
		};
		restartBtn.FlatAppearance.BorderSize = 0;
		restartBtn.Click += delegate { RestartSelected(); };

		Panel spacer = new Panel { Dock = DockStyle.Right, Width = 8 };

		Button refreshBtn = new Button
		{
			Text = "Refresh",
			Width = 82,
			Height = 28,
			Dock = DockStyle.Right,
			FlatStyle = FlatStyle.Flat,
			BackColor = Color.FromArgb(32, 32, 36),
			ForeColor = Color.FromArgb(242, 242, 244),
			Cursor = Cursors.Hand
		};
		refreshBtn.FlatAppearance.BorderSize = 0;
		refreshBtn.Click += delegate { LoadDrivers(); };

		top.Controls.Add(title);
		top.Controls.Add(refreshBtn);
		top.Controls.Add(spacer);
		top.Controls.Add(restartBtn);

		statusLbl.Dock = DockStyle.Bottom;
		statusLbl.Height = 32;
		statusLbl.Padding = new Padding(14, 6, 14, 4);
		statusLbl.ForeColor = Color.FromArgb(156, 162, 174);
		statusLbl.Font = new Font("Segoe UI", 9f);

		grid.Dock = DockStyle.Fill;
		grid.BackgroundColor = Color.FromArgb(13, 13, 15);
		grid.BorderStyle = BorderStyle.None;
		grid.RowHeadersVisible = false;
		grid.ReadOnly = true;
		grid.AllowUserToAddRows = false;
		grid.AllowUserToDeleteRows = false;
		grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
		grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
		grid.MultiSelect = false;
		grid.EnableHeadersVisualStyles = false;
		grid.GridColor = Color.FromArgb(25, 25, 30);
		grid.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(26, 26, 32);
		grid.ColumnHeadersDefaultCellStyle.ForeColor = Color.FromArgb(170, 175, 185);
		grid.ColumnHeadersDefaultCellStyle.Font = new Font("Segoe UI", 9f, FontStyle.Bold);
		grid.DefaultCellStyle.BackColor = Color.FromArgb(20, 20, 22);
		grid.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(24, 24, 28);
		grid.DefaultCellStyle.ForeColor = Color.FromArgb(242, 242, 244);
		grid.DefaultCellStyle.SelectionBackColor = Color.FromArgb(38, 60, 74);
		grid.RowTemplate.Height = 32;
		Theme(grid);

		grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Device", FillWeight = 32 });
		grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Provider", FillWeight = 18 });
		grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Driver Version", FillWeight = 16 });
		grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Status", FillWeight = 14 });
		grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Instance ID", FillWeight = 20 });

		Controls.Add(grid);
		Controls.Add(statusLbl);
		Controls.Add(top);

		LoadDrivers();
	}

	private static List<UsbDriverRow> QueryUsbDrivers(bool includeDriverMeta)
	{
		List<UsbDriverRow> list = new List<UsbDriverRow>();
		Dictionary<string, Tuple<string, string>> drvMap = new Dictionary<string, Tuple<string, string>>(StringComparer.OrdinalIgnoreCase);

		if (includeDriverMeta)
		{
			try
			{
				using ManagementObjectSearcher ds = new ManagementObjectSearcher("SELECT DeviceID, DriverProviderName, DriverVersion FROM Win32_PnPSignedDriver WHERE DeviceID LIKE 'USB%'");
				foreach (ManagementObject mo in ds.Get())
				{
					string id = Convert.ToString(mo["DeviceID"] ?? "");
					if (string.IsNullOrEmpty(id)) continue;
					string prov = Convert.ToString(mo["DriverProviderName"] ?? "");
					string ver = Convert.ToString(mo["DriverVersion"] ?? "");
					drvMap[id] = Tuple.Create(prov, ver);
				}
			}
			catch
			{
			}
		}

		try
		{
			using ManagementObjectSearcher ps = new ManagementObjectSearcher("SELECT Name, PNPDeviceID, ConfigManagerErrorCode FROM Win32_PnPEntity WHERE PNPDeviceID LIKE 'USB%'");
			foreach (ManagementObject mo in ps.Get())
			{
				string id = Convert.ToString(mo["PNPDeviceID"] ?? "");
				string name = Convert.ToString(mo["Name"] ?? "USB Device").Trim();
				int code = mo["ConfigManagerErrorCode"] != null ? Convert.ToInt32(mo["ConfigManagerErrorCode"]) : 0;
				string prov = "—";
				string ver = "—";
				if (drvMap.TryGetValue(id, out Tuple<string, string> meta))
				{
					if (!string.IsNullOrEmpty(meta.Item1)) prov = meta.Item1;
					if (!string.IsNullOrEmpty(meta.Item2)) ver = meta.Item2;
				}
				list.Add(new UsbDriverRow
				{
					Name = name,
					InstanceId = id,
					Provider = prov,
					Version = ver,
					ErrorCode = code,
					Status = code == 0 ? "✓ OK" : ("⚠ Code " + code)
				});
			}
		}
		catch
		{
		}

		list.Sort((a, b) =>
		{
			int c = (b.ErrorCode != 0).CompareTo(a.ErrorCode != 0);
			if (c != 0) return c;
			return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
		});
		return list;
	}

	public static DriverSummary GetSummary()
	{
		try
		{
			var list = QueryUsbDrivers(includeDriverMeta: false);
			if (list.Count == 0) return new DriverSummary { PillText = "Drivers: —" };
			int errs = list.Count(x => x.ErrorCode != 0);
			if (errs > 0)
			{
				return new DriverSummary { PillText = $"Drivers: {errs} Error ⚠", Warning = true };
			}
			return new DriverSummary { PillText = $"Drivers: {list.Count} OK", Warning = false };
		}
		catch
		{
			return new DriverSummary { PillText = "Drivers: —" };
		}
	}

	private void LoadDrivers()
	{
		grid.Rows.Clear();
		rows.Clear();
		rows.AddRange(QueryUsbDrivers(includeDriverMeta: true));
		int errs = 0;
		foreach (UsbDriverRow r in rows)
		{
			if (r.ErrorCode != 0) errs++;
			int idx = grid.Rows.Add(r.Name, r.Provider, r.Version, r.Status, r.InstanceId);
			grid.Rows[idx].Cells[3].Style.ForeColor = r.ErrorCode != 0
				? Color.FromArgb(255, 182, 46)
				: Color.FromArgb(89, 219, 136);
		}
		statusLbl.Text = string.Format("{0} USB device(s)  ·  {1}  ·  Select a device and click Restart Selected to reset via pnputil",
			rows.Count,
			errs > 0 ? (errs + " driver error(s) detected") : "All USB drivers healthy");
	}

	private void RestartSelected()
	{
		if (grid.SelectedRows.Count == 0)
		{
			statusLbl.Text = "Select a USB device first.";
			return;
		}
		int idx = grid.SelectedRows[0].Index;
		if (idx < 0 || idx >= rows.Count) return;
		UsbDriverRow target = rows[idx];
		try
		{
			ProcessStartInfo psi = new ProcessStartInfo("pnputil.exe", "/restart-device \"" + target.InstanceId + "\"")
			{
				UseShellExecute = true,
				Verb = "runas"
			};
			using Process p = Process.Start(psi);
			p?.WaitForExit(5000);
			statusLbl.Text = "Restart requested for " + target.Name;
			LoadDrivers();
		}
		catch (Exception ex)
		{
			statusLbl.Text = "Restart canceled or failed · " + ex.Message;
		}
	}
}
