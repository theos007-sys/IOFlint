using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Management;
using System.Windows.Forms;

internal sealed class StorageDiskItem
{
	public string Model = "";
	public string BusType = "Unknown";
	public string MediaType = "Disk";
	public string Capacity = "";
	public string Health = "Unknown";
	public string SmartNote = "";
	public bool IsWarning;
}

internal sealed class StorageSummary
{
	public string PillText = "Disks: —";
	public bool Warning;
}

internal class StorageBusForm : DarkWindow
{
	private readonly DataGridView grid = new DataGridView();
	private readonly Label statusLbl = new Label();

	public StorageBusForm()
	{
		Text = "IOFlint   ·   NVMe / SATA Storage Port & TRIM Diagnostics";
		BackColor = Color.FromArgb(13, 13, 15);
		ForeColor = Color.FromArgb(242, 242, 244);
		ClientSize = new Size(860, 420);
		MinimumSize = new Size(680, 320);
		StartPosition = FormStartPosition.CenterParent;

		Panel top = new Panel { Dock = DockStyle.Top, Height = 50, Padding = new Padding(14, 10, 14, 6) };
		Label title = new Label
		{
			Text = "Internal NVMe / SATA & USB Storage Bus Health",
			ForeColor = Color.FromArgb(242, 242, 244),
			Font = new Font("Segoe UI", 11f, FontStyle.Bold),
			Dock = DockStyle.Left,
			AutoSize = true
		};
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
		refreshBtn.Click += delegate { LoadDisks(); };
		top.Controls.Add(title);
		top.Controls.Add(refreshBtn);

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

		grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Drive Model", FillWeight = 30 });
		grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Bus", FillWeight = 12 });
		grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Type", FillWeight = 10 });
		grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Size", FillWeight = 12 });
		grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Health", FillWeight = 12 });
		grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "S.M.A.R.T. / Wear / Temp", FillWeight = 24 });

		Controls.Add(grid);
		Controls.Add(statusLbl);
		Controls.Add(top);

		LoadDisks();
	}

	private static string BusName(int code)
	{
		switch (code)
		{
			case 17: return "NVMe";
			case 11: return "SATA";
			case 7: return "USB";
			case 8: return "RAID";
			case 10: return "SAS";
			case 12: return "SD";
			default: return "Bus " + code;
		}
	}

	private static string MediaName(int code)
	{
		switch (code)
		{
			case 3: return "HDD";
			case 4: return "SSD";
			case 5: return "SCM";
			default: return "Disk";
		}
	}

	private static string HealthName(int code)
	{
		switch (code)
		{
			case 0: return "Healthy";
			case 1: return "Warning";
			case 2: return "Unhealthy";
			case 5: return "Unknown";
			default: return "Unknown";
		}
	}

	public static bool? IsTrimEnabled()
	{
		try
		{
			ProcessStartInfo psi = new ProcessStartInfo("fsutil", "behavior query DisableDeleteNotify")
			{
				UseShellExecute = false,
				RedirectStandardOutput = true,
				CreateNoWindow = true
			};
			using Process p = Process.Start(psi);
			if (p == null) return null;
			string outText = p.StandardOutput.ReadToEnd();
			p.WaitForExit(1500);
			if (outText.IndexOf("= 0", StringComparison.OrdinalIgnoreCase) >= 0) return true;
			if (outText.IndexOf("= 1", StringComparison.OrdinalIgnoreCase) >= 0) return false;
		}
		catch
		{
		}
		return null;
	}

	public static List<StorageDiskItem> QueryDisks()
	{
		List<StorageDiskItem> list = new List<StorageDiskItem>();
		Dictionary<string, string> smartByDev = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		try
		{
			ManagementScope scope = new ManagementScope(@"\\.\root\Microsoft\Windows\Storage");
			scope.Connect();
			try
			{
				using ManagementObjectSearcher rc = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT DeviceId, Temperature, Wear, PowerOnHours, ReadErrorsUncorrected, WriteErrorsUncorrected FROM MSFT_StorageReliabilityCounter"));
				foreach (ManagementObject mo in rc.Get())
				{
					string id = Convert.ToString(mo["DeviceId"] ?? "");
					List<string> parts = new List<string>();
					if (mo["Temperature"] != null && int.TryParse(mo["Temperature"].ToString(), out int t) && t > 0 && t < 120) parts.Add(t + "°C");
					if (mo["Wear"] != null && int.TryParse(mo["Wear"].ToString(), out int w) && w >= 0 && w <= 100) parts.Add("Wear " + w + "%");
					if (mo["PowerOnHours"] != null && long.TryParse(mo["PowerOnHours"].ToString(), out long h) && h > 0) parts.Add(h + "h");
					long errs = 0;
					if (mo["ReadErrorsUncorrected"] != null && long.TryParse(mo["ReadErrorsUncorrected"].ToString(), out long re)) errs += re;
					if (mo["WriteErrorsUncorrected"] != null && long.TryParse(mo["WriteErrorsUncorrected"].ToString(), out long we)) errs += we;
					if (errs > 0) parts.Add("⚠ " + errs + " err");
					if (parts.Count > 0 && !string.IsNullOrEmpty(id))
					{
						smartByDev[id] = string.Join(" · ", parts);
					}
				}
			}
			catch
			{
			}

			using ManagementObjectSearcher pd = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT DeviceId, FriendlyName, BusType, MediaType, Size, HealthStatus FROM MSFT_PhysicalDisk"));
			foreach (ManagementObject mo in pd.Get())
			{
				string id = Convert.ToString(mo["DeviceId"] ?? "");
				string model = Convert.ToString(mo["FriendlyName"] ?? "Storage Disk").Trim();
				int bus = mo["BusType"] != null ? Convert.ToInt32(mo["BusType"]) : 0;
				int media = mo["MediaType"] != null ? Convert.ToInt32(mo["MediaType"]) : 0;
				int health = mo["HealthStatus"] != null ? Convert.ToInt32(mo["HealthStatus"]) : -1;
				long bytes = mo["Size"] != null ? Convert.ToInt64(mo["Size"]) : 0;
				double gb = bytes / (1024.0 * 1024.0 * 1024.0);
				string cap = gb >= 1000 ? (gb / 1024.0).ToString("0.00") + " TB" : gb.ToString("0") + " GB";
				string smart = smartByDev.TryGetValue(id, out string sm) ? sm : "Run as Admin for S.M.A.R.T.";
				list.Add(new StorageDiskItem
				{
					Model = model,
					BusType = BusName(bus),
					MediaType = MediaName(media),
					Capacity = cap,
					Health = HealthName(health),
					SmartNote = smart,
					IsWarning = (health == 1 || health == 2) || smart.Contains("⚠")
				});
			}
		}
		catch
		{
		}
		return list;
	}

	public static StorageSummary GetSummary()
	{
		try
		{
			var disks = QueryDisks();
			bool? trim = IsTrimEnabled();
			if (disks.Count == 0) return new StorageSummary { PillText = "Disks: —" };
			if (disks.Any(d => d.IsWarning))
			{
				return new StorageSummary { PillText = "Disks: Health Warn ⚠", Warning = true };
			}
			if (trim == false)
			{
				return new StorageSummary { PillText = "Disks: TRIM Off ⚠", Warning = true };
			}
			int nvme = disks.Count(d => d.BusType == "NVMe");
			string label = nvme > 0 ? $"Disks: {nvme} NVMe / {disks.Count} Total" : $"Disks: {disks.Count} Healthy";
			return new StorageSummary { PillText = label, Warning = false };
		}
		catch
		{
			return new StorageSummary { PillText = "Disks: —" };
		}
	}

	private void LoadDisks()
	{
		grid.Rows.Clear();
		var disks = QueryDisks();
		bool? trim = IsTrimEnabled();
		foreach (StorageDiskItem d in disks)
		{
			int idx = grid.Rows.Add(d.Model, d.BusType, d.MediaType, d.Capacity, d.Health, d.SmartNote);
			grid.Rows[idx].Cells[4].Style.ForeColor = d.IsWarning ? Color.FromArgb(255, 182, 46) : Color.FromArgb(89, 219, 136);
		}
		string trimStr = trim == true ? "TRIM Enabled (Optimal)" : (trim == false ? "⚠ TRIM Disabled" : "TRIM Unknown");
		statusLbl.Text = $"{disks.Count} physical drive(s) detected · {trimStr}";
	}
}
