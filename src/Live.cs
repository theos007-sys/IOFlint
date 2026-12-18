using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

internal class Live : DarkWindow
{
	private const int WM_HOTKEY = 0x0312;
	private const int HOTKEY_HUD_ID = 0x5552;
	private const uint MOD_CONTROL = 0x0002;
	private const uint MOD_SHIFT = 0x0004;

	[DllImport("user32.dll")]
	private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

	[DllImport("user32.dll")]
	private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

	private Map map;

	private UsbSpeedMonitor speedMonitor = new UsbSpeedMonitor();

	private MiniHudForm miniHud;

	private NotifyIcon tray;



	private ToolStripMenuItem trayAlertsItem;

	private ToolStripMenuItem trayAutoScanItem;

	private readonly HashSet<string> knownDriveKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

	private bool initialDrivesSeeded;


	private Panel searchBar;

	private TextBox searchBox;


	private bool exiting;

	private bool beepOnDisconnect;


	private readonly List<UsbEventItem> eventLog = new List<UsbEventItem>();

	private readonly Dictionary<string, List<DateTime>> recentDisconnects = new Dictionary<string, List<DateTime>>(StringComparer.OrdinalIgnoreCase);

	private readonly HashSet<string> throttleAlerted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

	private Dictionary<string, Tuple<string, string, string>> lastTopology = new Dictionary<string, Tuple<string, string, string>>(StringComparer.OrdinalIgnoreCase);

	private Scan latestScan;

	private UsbSpeedSnapshot latestSpeeds = new UsbSpeedSnapshot();

	private System.Windows.Forms.Timer pulse = new System.Windows.Forms.Timer
	{
		Interval = 25
	};

	private System.Windows.Forms.Timer detect = new System.Windows.Forms.Timer
	{
		Interval = 12000
	};

	private System.Windows.Forms.Timer debounce = new System.Windows.Forms.Timer
	{
		Interval = 450
	};

	private System.Windows.Forms.Timer speedTimer = new System.Windows.Forms.Timer
	{
		Interval = 500
	};

	private bool busy;

	private bool again;

	private bool speedBusy;

	public Live()
	{
		Text = "IOFlint   ·   USB Topology, Storage, Network & Peripheral Diagnostics";
		BackColor = Color.FromArgb(13, 13, 15);
		float num;
		using (Graphics graphics = CreateGraphics())
		{
			num = graphics.DpiX / 96f;
		}
		Rectangle workingArea = Screen.FromControl(this).WorkingArea;
		base.ClientSize = new Size(Math.Min((int)(1190f * num), workingArea.Width - 40), Math.Min((int)(935f * num), workingArea.Height - 70));
		base.StartPosition = FormStartPosition.CenterScreen;
		MinimumSize = new Size(920, 540);
		map = new Map(num);
		map.Dock = DockStyle.Fill;
		base.Controls.Add(map);

		map.Read = delegate
		{
			RefreshTree(manual: true);
		};
		map.ToggleHud = ToggleMiniHud;
		map.OpenPollingTester = OpenPollingTester;
		map.OpenControllerTester = OpenControllerTester;
		map.OpenKeyboardTester = OpenKeyboardTester;
		map.OpenEventLog = OpenEventLogDialog;
		map.RunBenchmark = RunDriveBenchmark;
		map.SafeEject = RunSafeEject;
		map.RunVerify = RunDriveVerify;
		map.RunMalwareScan = key => RunDriveMalwareScan(key, isAuto: false);
		map.AutoScanChanged = v => { if (trayAutoScanItem != null) trayAutoScanItem.Checked = v; };
		map.OpenDriverHealth = OpenDriverHealthDialog;
		map.OpenEthernet = OpenEthernetMonitor;
		map.OpenStorage = OpenStorageDialog;
		SetupSearchBar();
		map.ToggleSuspend = ToggleSelectiveSuspend;
		map.PromptNickname = PromptPortNickname;

		SetupTray();

		base.Shown += delegate
		{
			map.Focus();
			RefreshTree(manual: true);
			detect.Start();
			pulse.Start();
			speedTimer.Start();
			SampleSpeeds();
			RefreshIoHealthAsync();
		};
		pulse.Tick += delegate
		{
			if (base.WindowState != FormWindowState.Minimized && base.Visible)
			{
				map.Frame();
			}
		};
		detect.Tick += delegate
		{
			if (base.WindowState != FormWindowState.Minimized)
			{
				RefreshTree(manual: false);
			}
		};
		debounce.Tick += delegate
		{
			debounce.Stop();
			RefreshTree(manual: false);
		};
		speedTimer.Tick += delegate
		{
			bool hudVisible = miniHud != null && !miniHud.IsDisposed && miniHud.Visible;
			if (base.Visible || hudVisible || map.AlertsEnabled)
			{
				SampleSpeeds();
			}
		};
		base.KeyPreview = true;
		base.KeyDown += delegate(object o, KeyEventArgs e)
		{
			if (e.KeyCode == Keys.F5)
			{
				RefreshTree(manual: true);
			}
			if (e.Control && e.KeyCode == Keys.F)
			{
				ShowSearchBar();
				e.SuppressKeyPress = true;
				return;
			}
			if (e.KeyCode == Keys.Escape)
			{
				if (searchBar != null && searchBar.Visible)
				{
					HideSearchBar();
					return;
				}
				map.CloseDetails();
			}
			if (e.KeyCode == Keys.Space)
			{
				map.Toggle();
			}
		};
	}

	protected override void OnHandleCreated(EventArgs e)
	{
		base.OnHandleCreated(e);
		try
		{
			RegisterHotKey(Handle, HOTKEY_HUD_ID, MOD_CONTROL | MOD_SHIFT, (uint)Keys.U);
		}
		catch
		{
		}
	}

	private void SetupTray()
	{
		ContextMenuStrip menu = new ContextMenuStrip();
		menu.Items.Add("Show IOFlint", null, delegate { ShowFromTray(); });
		menu.Items.Add("Toggle Mini HUD (Ctrl+Shift+U)", null, delegate { ToggleMiniHud(); });
		menu.Items.Add(new ToolStripSeparator());
		menu.Items.Add("Mouse Polling Tester", null, delegate { OpenPollingTester(); });
		menu.Items.Add("Controller Polling & Drift Tester", null, delegate { OpenControllerTester(); });
		menu.Items.Add("Keyboard Chatter & NKRO Tester", null, delegate { OpenKeyboardTester(); });
		menu.Items.Add("USB Driver Health & Reset", null, delegate { OpenDriverHealthDialog(); });
		menu.Items.Add("Network (Ethernet & Wi-Fi) Diagnostics", null, delegate { OpenEthernetMonitor(); });
		menu.Items.Add("Internal Storage (NVMe / SATA) Health", null, delegate { OpenStorageDialog(); });
		menu.Items.Add("Disconnect Event Timeline", null, delegate { OpenEventLogDialog(); });
		menu.Items.Add(new ToolStripSeparator());
		trayAlertsItem = new ToolStripMenuItem("Throttle & Disconnect Alerts", null, delegate
		{
			bool next = !map.AlertsEnabled;
			map.SetAlertsEnabled(next);
			trayAlertsItem.Checked = next;
			map.Status(next ? "Throttle & disconnect alerts enabled" : "Alerts muted");
		}) { Checked = map.AlertsEnabled };
		menu.Items.Add(trayAlertsItem);
		trayAutoScanItem = new ToolStripMenuItem("Auto-Scan New USB Drives", null, delegate
		{
			bool next = !map.AutoScanUsb;
			map.SetAutoScanUsb(next);
			trayAutoScanItem.Checked = next;
			map.Status(next ? "Auto malware scan on new USB drives enabled" : "Auto malware scan disabled");
		}) { Checked = map.AutoScanUsb };
		menu.Items.Add(trayAutoScanItem);
		menu.Items.Add(new ToolStripSeparator());
		menu.Items.Add("Hide to Tray", null, delegate { Hide(); });
		menu.Items.Add("Exit", null, delegate
		{
			exiting = true;
			Close();
		});

		tray = new NotifyIcon
		{
			Icon = base.Icon ?? SystemIcons.Application,
			Text = "IOFlint",
			Visible = true,
			ContextMenuStrip = menu
		};
		tray.DoubleClick += delegate { ShowFromTray(); };
	}

	private void ShowBalloon(string title, string text, ToolTipIcon icon = ToolTipIcon.Warning)
	{
		if (tray != null && map.AlertsEnabled)
		{
			try
			{
				tray.ShowBalloonTip(3500, title, text, icon);
			}
			catch
			{
			}
		}
	}

	private void ShowFromTray()
	{
		Show();
		if (base.WindowState == FormWindowState.Minimized)
		{
			base.WindowState = FormWindowState.Normal;
		}
		Activate();
	}

	private void ToggleMiniHud()
	{
		if (miniHud == null || miniHud.IsDisposed)
		{
			miniHud = new MiniHudForm();
			miniHud.UpdateSnapshot(latestSpeeds);
		}
		if (miniHud.Visible)
		{
			miniHud.Hide();
			map.Status("Mini HUD hidden (Ctrl+Shift+U to toggle)");
		}
		else
		{
			miniHud.Show();
			map.Status("Mini HUD active · Ctrl+Shift+U to toggle");
		}
	}

	private void OpenPollingTester()
	{
		using PollingTesterForm dlg = new PollingTesterForm();
		dlg.ShowDialog(this);
	}

	private void OpenControllerTester()
	{
		using ControllerTesterForm dlg = new ControllerTesterForm();
		dlg.ShowDialog(this);
	}

	private void OpenKeyboardTester()
	{
		using KeyboardTesterForm dlg = new KeyboardTesterForm();
		dlg.ShowDialog(this);
	}

	private void OpenEventLogDialog()
	{
		using EventLogForm dlg = new EventLogForm(eventLog, beepOnDisconnect, v =>
		{
			beepOnDisconnect = v;
			map.Status(v ? "Cable-wiggle disconnect beep enabled" : "Disconnect beep disabled");
		});
		dlg.ShowDialog(this);
	}

	private EthernetMonitorForm ethernetForm;

	private void OpenEthernetMonitor()
	{
		if (ethernetForm == null || ethernetForm.IsDisposed)
		{
			ethernetForm = new EthernetMonitorForm();
		}
		if (ethernetForm.WindowState == FormWindowState.Minimized)
		{
			ethernetForm.WindowState = FormWindowState.Normal;
		}
		if (!ethernetForm.Visible)
		{
			ethernetForm.Show(this);
		}
		ethernetForm.BringToFront();
		ethernetForm.Activate();
	}

	private void OpenDriverHealthDialog()
	{
		using DeviceHealthForm dlg = new DeviceHealthForm();
		dlg.ShowDialog(this);
		RefreshIoHealthAsync();
	}

	private void OpenStorageDialog()
	{
		using StorageBusForm dlg = new StorageBusForm();
		dlg.ShowDialog(this);
		RefreshIoHealthAsync();
	}

	private bool healthBusy;

	private async void RefreshIoHealthAsync()
	{
		if (healthBusy || base.IsDisposed)
		{
			return;
		}
		healthBusy = true;
		try
		{
			IoHealthSnapshot snap = await Task.Run(() =>
			{
				var drv = DeviceHealthForm.GetSummary();
				var net = EthernetMonitorForm.GetSummary();
				var disk = StorageBusForm.GetSummary();
				return new IoHealthSnapshot
				{
					DriverText = drv.PillText,
					DriverWarn = drv.Warning,
					NetText = net.PillText,
					NetWarn = net.Warning,
					DiskText = disk.PillText,
					DiskWarn = disk.Warning
				};
			});
			if (!base.IsDisposed)
			{
				map.UpdateIoHealth(snap);
			}
		}
		catch
		{
		}
		finally
		{
			healthBusy = false;
		}
	}

	private async void RunDriveBenchmark(string driveKey)
	{
		map.Status("Running 64 MB Seq + 4K USB benchmark…");
		string summary = await speedMonitor.RunQuickBenchmarkAsync(driveKey);
		if (!base.IsDisposed)
		{
			map.Status(summary);
			SampleSpeeds();
		}
	}

	private void SetupSearchBar()
	{
		searchBar = new Panel
		{
			Dock = DockStyle.Top,
			Height = 38,
			BackColor = Color.FromArgb(20, 22, 28),
			Padding = new Padding(14, 6, 14, 6),
			Visible = false
		};
		Label lbl = new Label
		{
			Text = "Filter ports (name, VID:PID, speed, label):",
			ForeColor = Color.FromArgb(160, 168, 180),
			Dock = DockStyle.Left,
			AutoSize = true,
			Padding = new Padding(0, 4, 10, 0),
			Font = new Font("Segoe UI", 9f)
		};
		searchBox = new TextBox
		{
			Dock = DockStyle.Fill,
			BackColor = Color.FromArgb(13, 13, 15),
			ForeColor = Color.FromArgb(242, 242, 244),
			BorderStyle = BorderStyle.FixedSingle,
			Font = new Font("Segoe UI", 9.5f)
		};
		searchBox.TextChanged += delegate { map.SetSearchQuery(searchBox.Text); };
		Button clr = new Button
		{
			Text = "×",
			Dock = DockStyle.Right,
			Width = 30,
			FlatStyle = FlatStyle.Flat,
			BackColor = Color.FromArgb(32, 34, 40),
			ForeColor = Color.FromArgb(242, 242, 244),
			Cursor = Cursors.Hand
		};
		clr.FlatAppearance.BorderSize = 0;
		clr.Click += delegate { HideSearchBar(); };
		searchBar.Controls.Add(searchBox);
		searchBar.Controls.Add(lbl);
		searchBar.Controls.Add(clr);
		Controls.Add(searchBar);
	}

	private void ShowSearchBar()
	{
		searchBar.Visible = true;
		searchBox.Focus();
		searchBox.SelectAll();
	}

	private void HideSearchBar()
	{
		searchBox.Text = "";
		searchBar.Visible = false;
		map.SetSearchQuery("");
		map.Focus();
	}

	private async void RunDriveVerify(string driveKey)
	{
		map.Status("Running 32 MB SHA-256 drive integrity check…");
		string summary = await speedMonitor.RunCapacityCheckAsync(driveKey);
		if (!base.IsDisposed)
		{
			map.Status(summary);
			SampleSpeeds();
		}
	}

	private async void RunDriveMalwareScan(string driveKey, bool isAuto)
	{
		UsbDriveSpeed drv = latestSpeeds?.Drives?.FirstOrDefault(d => d.Key == driveKey);
		string label = drv != null && !string.IsNullOrEmpty(drv.FirstRoot) ? drv.FirstRoot : "USB drive";
		map.Status((isAuto ? "Auto-scanning " : "Scanning ") + label + " for malware…");
		SampleSpeeds();
		MalwareScanResult res = await speedMonitor.RunMalwareScanAsync(driveKey);
		if (!base.IsDisposed && res != null)
		{
			map.Status(label + " · " + res.Summary);
			if (res.ThreatFound)
			{
				ShowBalloon("USB Malware Warning (" + label + ")", res.Summary, ToolTipIcon.Error);
			}
			else if (isAuto)
			{
				ShowBalloon("USB Drive Clean (" + label + ")", res.Summary, ToolTipIcon.Info);
			}
			SampleSpeeds();
		}
	}

	private void CheckNewDrivesForAutoScan(UsbSpeedSnapshot snap)
	{
		if (snap == null || snap.Drives == null) return;
		HashSet<string> currentKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (UsbDriveSpeed d in snap.Drives)
		{
			if (string.IsNullOrEmpty(d.Key)) continue;
			currentKeys.Add(d.Key);
			if (initialDrivesSeeded && !knownDriveKeys.Contains(d.Key) && !string.IsNullOrEmpty(d.FirstRoot) && map.AutoScanUsb)
			{
				knownDriveKeys.Add(d.Key);
				RunDriveMalwareScan(d.Key, isAuto: true);
			}
		}
		if (!initialDrivesSeeded)
		{
			foreach (string k in currentKeys) knownDriveKeys.Add(k);
			initialDrivesSeeded = true;
		}
		else
		{
			// Remove unplugged drives so re-plugging them triggers a fresh auto-scan
			knownDriveKeys.RemoveWhere(k => !currentKeys.Contains(k));
			foreach (string k in currentKeys) knownDriveKeys.Add(k);
		}
	}

	private async void RunSafeEject(string driveKey)
	{
		map.Status("Requesting safe eject…");
		string msg = await Task.Run(() => speedMonitor.SafeEjectDrive(driveKey));
		if (!base.IsDisposed)
		{
			map.Status(msg);
			RefreshTree(manual: false);
		}
	}

	private void ToggleSelectiveSuspend(string currentStatus)
	{
		try
		{
			bool currentlyEnabled = string.Equals(currentStatus, "Enabled", StringComparison.OrdinalIgnoreCase);
			string targetVal = currentlyEnabled ? "0" : "1";
			ProcessStartInfo psi = new ProcessStartInfo
			{
				FileName = "powercfg.exe",
				Arguments = "/SETACVALUEINDEX SCHEME_CURRENT 2a737441-1930-4402-8d77-b2bebba308a3 48e6b7a6-50f5-4782-a5d4-53bb8f07e226 " + targetVal,
				UseShellExecute = false,
				CreateNoWindow = true
			};
			using (Process p = Process.Start(psi))
			{
				p?.WaitForExit(3000);
				if (p != null && p.ExitCode == 0)
				{
					using Process p2 = Process.Start(new ProcessStartInfo
					{
						FileName = "powercfg.exe",
						Arguments = "/SETACTIVE SCHEME_CURRENT",
						UseShellExecute = false,
						CreateNoWindow = true
					});
					p2?.WaitForExit(3000);
					map.Status("USB selective suspend (AC) set to " + (currentlyEnabled ? "Disabled" : "Enabled"));
					RefreshTree(manual: false);
					return;
				}
			}
		}
		catch
		{
		}
		try
		{
			Process.Start(new ProcessStartInfo
			{
				FileName = "control.exe",
				Arguments = "powercfg.cpl,,3",
				UseShellExecute = true
			});
			map.Status("Opened Windows Power Options");
		}
		catch (Exception ex)
		{
			map.Status("Power Options error · " + ex.Message);
		}
	}

	private string PromptPortNickname(string portPath, string existing)
	{
		using Form dlg = new Form();
		dlg.Text = "Label Port " + portPath;
		dlg.BackColor = Color.FromArgb(20, 20, 22);
		dlg.ForeColor = Color.FromArgb(242, 242, 244);
		dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
		dlg.StartPosition = FormStartPosition.CenterParent;
		dlg.MaximizeBox = false;
		dlg.MinimizeBox = false;
		dlg.ClientSize = new Size(360, 128);

		Label lbl = new Label
		{
			Text = "Physical label for " + portPath + " (leave empty to clear):",
			Location = new Point(16, 14),
			Size = new Size(328, 22),
			Font = new Font("Segoe UI", 9.5f)
		};
		TextBox tb = new TextBox
		{
			Text = existing ?? "",
			Location = new Point(16, 42),
			Size = new Size(328, 26),
			BackColor = Color.FromArgb(13, 13, 15),
			ForeColor = Color.FromArgb(242, 242, 244),
			Font = new Font("Segoe UI", 10f)
		};
		Button ok = new Button
		{
			Text = "Save",
			DialogResult = DialogResult.OK,
			Location = new Point(182, 82),
			Size = new Size(76, 30),
			FlatStyle = FlatStyle.Flat,
			BackColor = Color.FromArgb(89, 219, 136),
			ForeColor = Color.FromArgb(13, 13, 15)
		};
		Button cancel = new Button
		{
			Text = "Cancel",
			DialogResult = DialogResult.Cancel,
			Location = new Point(268, 82),
			Size = new Size(76, 30),
			FlatStyle = FlatStyle.Flat,
			BackColor = Color.FromArgb(32, 32, 36),
			ForeColor = Color.FromArgb(242, 242, 244)
		};
		dlg.Controls.AddRange(new Control[] { lbl, tb, ok, cancel });
		dlg.AcceptButton = ok;
		dlg.CancelButton = cancel;
		return dlg.ShowDialog(this) == DialogResult.OK ? tb.Text : null;
	}

	private void RecordTopologyEvents(Scan scan)
	{
		Dictionary<string, Tuple<string, string, string>> cur = new Dictionary<string, Tuple<string, string, string>>(StringComparer.OrdinalIgnoreCase);
		foreach (Controller c in scan.Controllers)
		{
			foreach (Port p in c.All.Where(x => x.Status == 1 && !string.IsNullOrEmpty(x.Path)))
			{
				cur[p.Path] = Tuple.Create(p.Id ?? "", p.Name ?? "USB Device", p.Speed ?? "");
			}
		}

		if (lastTopology.Count > 0)
		{
			DateTime now = DateTime.Now;
			foreach (KeyValuePair<string, Tuple<string, string, string>> kv in lastTopology)
			{
				if (!cur.TryGetValue(kv.Key, out Tuple<string, string, string> nowVal) || nowVal.Item1 != kv.Value.Item1)
				{
					string id = kv.Value.Item1;
					bool brownout = false;
					if (!string.IsNullOrEmpty(id))
					{
						if (!recentDisconnects.TryGetValue(id, out List<DateTime> times))
						{
							times = new List<DateTime>();
							recentDisconnects[id] = times;
						}
						times.Add(now);
						times.RemoveAll(t => (now - t).TotalMinutes > 5.0);
						brownout = times.Count >= 2;
					}
					eventLog.Add(new UsbEventItem
					{
						Time = now,
						Kind = "Removed",
						PortPath = kv.Key,
						Device = kv.Value.Item2,
						Detail = brownout ? "Repeated disconnect (possible brownout / flaky cable)" : ("USB ID " + id),
						IsWarning = brownout
					});
					if (beepOnDisconnect)
					{
						int freq = brownout ? 1200 : 880;
						ThreadPool.QueueUserWorkItem(_ =>
						{
							try { Console.Beep(freq, 110); }
							catch { try { System.Media.SystemSounds.Exclamation.Play(); } catch { } }
						});
					}
					if (brownout)
					{
						ShowBalloon("USB Disconnect Warning", kv.Value.Item2 + " disconnected repeatedly on " + kv.Key + " (check cable or hub power).");
					}
				}
			}

			foreach (KeyValuePair<string, Tuple<string, string, string>> kv in cur)
			{
				if (!lastTopology.TryGetValue(kv.Key, out Tuple<string, string, string> oldVal) || oldVal.Item1 != kv.Value.Item1)
				{
					eventLog.Add(new UsbEventItem
					{
						Time = now,
						Kind = "Arrived",
						PortPath = kv.Key,
						Device = kv.Value.Item2,
						Detail = kv.Value.Item3 + " · " + kv.Value.Item1
					});
				}
				else if (oldVal.Item3 != kv.Value.Item3)
				{
					eventLog.Add(new UsbEventItem
					{
						Time = now,
						Kind = "Speed Change",
						PortPath = kv.Key,
						Device = kv.Value.Item2,
						Detail = oldVal.Item3 + " → " + kv.Value.Item3,
						IsWarning = true
					});
				}
			}
			while (eventLog.Count > 300)
			{
				eventLog.RemoveAt(0);
			}
		}
		lastTopology = cur;
	}

	private async void SampleSpeeds()
	{
		if (speedBusy || base.IsDisposed)
		{
			return;
		}
		speedBusy = true;
		try
		{
			UsbSpeedSnapshot snap = await Task.Run(() => speedMonitor.Sample());
			if (!base.IsDisposed)
			{
				latestSpeeds = snap;
				map.UpdateSpeeds(snap);
				if (miniHud != null && !miniHud.IsDisposed)
				{
					miniHud.UpdateSnapshot(snap);
				}
				if (tray != null)
				{
					string tip = "IOFlint · W " + UsbSpeedMonitor.FormatSpeed(snap.TotalWriteBps) + " / R " + UsbSpeedMonitor.FormatSpeed(snap.TotalReadBps);
					tray.Text = tip.Length > 63 ? tip.Substring(0, 63) : tip;
				}
				// Thermal throttle alert check
				if (map.AlertsEnabled)
				{
					double threshBps = map.ThrottleAlertMBps * 1024.0 * 1024.0;
					foreach (UsbDriveSpeed d in snap.Drives)
					{
						if (d.PeakWriteBps >= threshBps * 2.0 && d.WriteBps > 1024.0 * 1024.0 && d.WriteBps < threshBps)
						{
							if (throttleAlerted.Add(d.Key))
							{
								ShowBalloon("USB Write Speed Drop", d.Model + " dropped to " + UsbSpeedMonitor.FormatSpeed(d.WriteBps) + " (peak " + UsbSpeedMonitor.FormatSpeed(d.PeakWriteBps) + "). Possible thermal or cache throttle.");
							}
						}
						else if (d.WriteBps < 10240.0)
						{
							throttleAlerted.Remove(d.Key);
						}
					}
				}
			}
		}
		catch
		{
		}
		finally
		{
			speedBusy = false;
		}
	}

	protected override void WndProc(ref Message m)
	{
		if (m.Msg == WM_HOTKEY && m.WParam.ToInt32() == HOTKEY_HUD_ID)
		{
			ToggleMiniHud();
			return;
		}
		base.WndProc(ref m);
		if (m.Msg == 537 && !base.IsDisposed && debounce != null)
		{
			debounce.Stop();
			debounce.Start();
		}
	}

	protected override void OnFormClosing(FormClosingEventArgs e)
	{
		if (!exiting && e.CloseReason == CloseReason.UserClosing && miniHud != null && !miniHud.IsDisposed && miniHud.Visible)
		{
			e.Cancel = true;
			Hide();
			return;
		}
		base.OnFormClosing(e);
	}

	protected override void Dispose(bool disposing)
	{
		if (disposing)
		{
			try { UnregisterHotKey(Handle, HOTKEY_HUD_ID); } catch { }
			pulse.Dispose();
			detect.Dispose();
			debounce.Dispose();
			speedTimer.Dispose();
			speedMonitor.Dispose();
			if (miniHud != null && !miniHud.IsDisposed)
			{
				miniHud.Dispose();
			}
			if (tray != null)
			{
				tray.Visible = false;
				tray.Dispose();
			}
		}
		base.Dispose(disposing);
	}

	private async void RefreshTree(bool manual)
	{
		if (busy)
		{
			again = true;
			return;
		}
		busy = true;
		if (manual)
		{
			map.Status("Scanning…");
			RefreshIoHealthAsync();
		}
		try
		{
			try
			{
				var result = await Task.Run(() =>
				{
					Scan scan = new Reader().Run();
					speedMonitor.SetScan(scan);
					speedMonitor.RefreshDrives();
					UsbSpeedSnapshot snap = speedMonitor.Sample();
					return Tuple.Create(scan, snap);
				});
				if (!base.IsDisposed)
				{
					latestScan = result.Item1;
					latestSpeeds = result.Item2;
					RecordTopologyEvents(result.Item1);
					map.UpdateSpeeds(result.Item2);
					map.UpdateData(result.Item1, manual);
					CheckNewDrivesForAutoScan(result.Item2);
				}
			}
			catch (Exception ex)
			{
				if (!base.IsDisposed)
				{
					map.Status("Scan failed · " + ex.Message);
				}
			}
		}
		finally
		{
			busy = false;
			if (again && !base.IsDisposed)
			{
				again = false;
				debounce.Start();
			}
		}
	}

	public static int Test()
	{
		using (Map map = new Map(1f))
		{
			map.Size = new Size(1170, 1560);
			map.CreateControl();
			Scan scan = new Reader().Run();
			if (!scan.Controllers.Any((Controller c) => !c.Partial))
			{
				return 2;
			}
			map.UpdateData(scan, manual: true);
			map.Snapshot("map.png", 0.25);
			map.Snapshot("motion.png", 0.85);
			map.Toggle();
			map.Snapshot("expanded.png", 1.0);
			map.Size = new Size(1170, 780);
			map.CheckScroll();
			map.UpdateData(new Scan(), manual: false);
			map.UpdateData(scan, manual: false);
			if (map.PulseCount < 1)
			{
				return 3;
			}
		}
		using Live live = new Live();
		live.Opacity = 0.0;
		live.ShowInTaskbar = false;
		live.Show();
		Stopwatch stopwatch = Stopwatch.StartNew();
		while (live.map.Scans == 0 && stopwatch.ElapsedMilliseconds < 5000)
		{
			Application.DoEvents();
			Thread.Sleep(10);
		}
		if (live.map.Scans == 0)
		{
			return 4;
		}
		Message m = Message.Create(live.Handle, 537, (IntPtr)7, IntPtr.Zero);
		live.WndProc(ref m);
		while (live.map.Scans < 2 && stopwatch.ElapsedMilliseconds < 8000)
		{
			Application.DoEvents();
			Thread.Sleep(10);
		}
		if (live.map.Scans < 2 || live.map.Ticks < 2)
		{
			return 5;
		}
		live.map.CheckControls();
		return 0;
	}
}
