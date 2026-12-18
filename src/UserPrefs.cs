using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

internal class BaselineEntry
{
	public string Path = "";
	public string Id = "";
	public string Name = "";
	public string Speed = "";
}

internal class UserPrefs
{
	private static readonly string Dir = Path.Combine(
		Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
		"IOFlint");

	private static readonly string FilePath = Path.Combine(Dir, "settings.txt");

	public Dictionary<string, string> Nicknames { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

	public Dictionary<string, BaselineEntry> Baseline { get; } = new Dictionary<string, BaselineEntry>(StringComparer.OrdinalIgnoreCase);

	public bool AlertsEnabled { get; set; } = true;

	public double ThrottleAlertMBps { get; set; } = 30.0;

	public bool AutoScanUsb { get; set; } = true;



	public bool HasBaseline => Baseline.Count > 0;

	public static UserPrefs Load()
	{
		UserPrefs prefs = new UserPrefs();
		try
		{
			if (!File.Exists(FilePath))
			{
				return prefs;
			}
			foreach (string raw in File.ReadAllLines(FilePath, Encoding.UTF8))
			{
				if (string.IsNullOrWhiteSpace(raw))
				{
					continue;
				}
				string[] parts = raw.Split('\t');
				if (parts.Length >= 3 && parts[0] == "NICK")
				{
					prefs.Nicknames[parts[1]] = parts[2];
				}
				else if (parts.Length >= 5 && parts[0] == "BASE")
				{
					prefs.Baseline[parts[1]] = new BaselineEntry
					{
						Path = parts[1],
						Id = parts[2],
						Speed = parts[3],
						Name = parts[4]
					};
				}
				else if (parts.Length >= 3 && parts[0] == "OPT")
				{
					if (parts[1] == "ALERTS")
					{
						prefs.AlertsEnabled = parts[2] == "1";
					}
					else if (parts[1] == "THROTTLE_MBPS" && double.TryParse(parts[2], out double v) && v > 0)
					{
						prefs.ThrottleAlertMBps = v;
					}
					else if (parts[1] == "AUTO_SCAN_USB")
					{
						prefs.AutoScanUsb = parts[2] == "1";
					}
				}
			}
		}
		catch
		{
		}
		return prefs;
	}

	public void Save()
	{
		try
		{
			Directory.CreateDirectory(Dir);
			List<string> lines = new List<string>();
			lines.Add("OPT\tALERTS\t" + (AlertsEnabled ? "1" : "0"));
			lines.Add("OPT\tTHROTTLE_MBPS\t" + ThrottleAlertMBps.ToString("0.0"));
			lines.Add("OPT\tAUTO_SCAN_USB\t" + (AutoScanUsb ? "1" : "0"));
			foreach (KeyValuePair<string, string> kv in Nicknames.OrderBy(k => k.Key))
			{
				if (!string.IsNullOrWhiteSpace(kv.Value))
				{
					lines.Add("NICK\t" + Clean(kv.Key) + "\t" + Clean(kv.Value));
				}
			}
			foreach (KeyValuePair<string, BaselineEntry> kv in Baseline.OrderBy(k => k.Key))
			{
				BaselineEntry b = kv.Value;
				lines.Add("BASE\t" + Clean(b.Path) + "\t" + Clean(b.Id) + "\t" + Clean(b.Speed) + "\t" + Clean(b.Name));
			}
			File.WriteAllLines(FilePath, lines, Encoding.UTF8);
		}
		catch
		{
		}
	}

	private static string Clean(string s)
	{
		return (s ?? "").Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ').Trim();
	}

	public string GetNickname(string portPath)
	{
		if (string.IsNullOrEmpty(portPath))
		{
			return "";
		}
		return Nicknames.TryGetValue(portPath, out string val) ? val : "";
	}

	public void SetNickname(string portPath, string label)
	{
		if (string.IsNullOrEmpty(portPath))
		{
			return;
		}
		string cleaned = Clean(label);
		if (string.IsNullOrEmpty(cleaned))
		{
			Nicknames.Remove(portPath);
		}
		else
		{
			Nicknames[portPath] = cleaned;
		}
		Save();
	}

	public void SaveBaseline(Scan scan)
	{
		Baseline.Clear();
		if (scan != null)
		{
			foreach (Controller c in scan.Controllers)
			{
				foreach (Port p in c.All.Where(x => x.Status == 1 && !string.IsNullOrEmpty(x.Path)))
				{
					Baseline[p.Path] = new BaselineEntry
					{
						Path = p.Path,
						Id = p.Id ?? "",
						Speed = p.Speed ?? "",
						Name = p.Name ?? ""
					};
				}
			}
		}
		Save();
	}

	public void ClearBaseline()
	{
		Baseline.Clear();
		Save();
	}

	private static int SpeedRank(string speed)
	{
		return speed switch
		{
			"Low" => 1,
			"Full" => 2,
			"High" => 3,
			"SuperSpeed" => 4,
			"SuperSpeed+" => 5,
			_ => 0,
		};
	}

	public string CheckDrift(Port p)
	{
		if (!HasBaseline || p == null || p.Status != 1 || string.IsNullOrEmpty(p.Path))
		{
			return "";
		}
		if (Baseline.TryGetValue(p.Path, out BaselineEntry expected))
		{
			if (!string.IsNullOrEmpty(expected.Id) && !string.IsNullOrEmpty(p.Id) && !expected.Id.Equals(p.Id, StringComparison.OrdinalIgnoreCase))
			{
				return "Changed";
			}
			if (SpeedRank(p.Speed) > 0 && SpeedRank(expected.Speed) > SpeedRank(p.Speed))
			{
				return "Speed drop";
			}
			return "";
		}
		if (!string.IsNullOrEmpty(p.Id))
		{
			BaselineEntry movedFrom = Baseline.Values.FirstOrDefault(b => b.Id.Equals(p.Id, StringComparison.OrdinalIgnoreCase));
			if (movedFrom != null)
			{
				return "Moved (" + movedFrom.Path + ")";
			}
		}
		return "New";
	}
}
