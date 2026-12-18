using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Security.Cryptography;
using System.Threading.Tasks;
using Microsoft.Win32;

internal class UsbDriveSpeed
{
	public string Key = "";
	public int DiskIndex;
	public string Model = "";
	public string Letters = "";
	public string FirstRoot = "";
	public string Capacity = "";
	public ulong SizeBytes;
	public string InterfaceType = "";
	public string Protocol = "USB";
	public string UsbId = "";
	public string PortPath = "";
	public string ControllerKey = "";
	public string LinkSpeed = "";
	public string Bottleneck = "";
	public string BenchSummary = "";
	public int TempC = -1;
	public string SmartHealth = "";
	public string CableGrade = "";
	public string WriteCachePolicy = "";
	public string VerifySummary = "";
	public string ScanSummary = "";
	public string ScanDetail = "";
	public bool ScanThreat;
	public bool ScanRunning;
	public bool BenchRunning;
	public double WriteBps;
	public double ReadBps;
	public double PeakWriteBps;
	public double[] History = Array.Empty<double>();
}

internal class UsbSpeedSnapshot
{
	public List<UsbDriveSpeed> Drives = new List<UsbDriveSpeed>();
	public Dictionary<string, double> ControllerWriteBps = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
	public Dictionary<string, double> ControllerReadBps = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
	public double TotalWriteBps;
	public double TotalReadBps;
	public bool Ready;
	public string Note = "";
}

internal class UsbSpeedMonitor : IDisposable
{
	private class TrackedDrive
	{
		public string Key = "";
		public int DiskIndex;
		public string Model = "";
		public string Letters = "";
		public string FirstRoot = "";
		public string Capacity = "";
		public ulong SizeBytes;
		public string InterfaceType = "";
		public string Protocol = "USB";
		public string UsbId = "";
		public string PortPath = "";
		public string ControllerKey = "";
		public string LinkSpeed = "";
		public string BenchSummary = "";
	public int TempC = -1;
	public string SmartHealth = "";
	public string CableGrade = "";
	public string WriteCachePolicy = "";
	public string VerifySummary = "";
		public string ScanSummary = "";
		public string ScanDetail = "";
		public bool ScanThreat;
		public bool ScanRunning;
		public bool BenchRunning;
		public string InstanceName = "";
		public PerformanceCounter WriteCounter;
		public PerformanceCounter ReadCounter;
		public double WriteBps;
		public double ReadBps;
		public double PeakWriteBps;
		public Queue<double> History = new Queue<double>(64);
	}

	private static readonly Regex VidPidRx = new Regex(@"VID_([0-9A-F]{4})&PID_([0-9A-F]{4})", RegexOptions.IgnoreCase);

	private readonly object gate = new object();
	private readonly List<TrackedDrive> drives = new List<TrackedDrive>();
	private Scan lastScan;
	private bool useWmiFallback;
	private bool initialized;
	private string lastNote = "";
	private bool disposed;

	[DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
	private static extern int CM_Locate_DevNodeW(out uint devInst, string deviceId, int flags);

	[DllImport("cfgmgr32.dll")]
	private static extern int CM_Get_Parent(out uint parent, uint devInst, int flags);

	[DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
	private static extern int CM_Get_Device_IDW(uint devInst, StringBuilder buffer, int bufferLen, int flags);

	[DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
	private static extern int CM_Request_Device_EjectW(uint devInst, out int pVetoType, StringBuilder pszVetoName, int ulNameLength, int ulFlags);

	public async Task<MalwareScanResult> RunMalwareScanAsync(string driveKey)
	{
		string root = "";
		lock (gate)
		{
			TrackedDrive td = drives.FirstOrDefault(x => x.Key == driveKey);
			if (td == null) return new MalwareScanResult { Summary = "Drive disconnected." };
			if (td.ScanRunning) return new MalwareScanResult { Summary = "Malware scan already running." };
			if (string.IsNullOrEmpty(td.FirstRoot)) return new MalwareScanResult { Summary = "Drive has no mounted drive letter." };
			root = td.FirstRoot;
			td.ScanRunning = true;
			td.ScanThreat = false;
			td.ScanSummary = "Scanning for malware…";
			td.ScanDetail = "Running USB root check and Windows Defender scan on " + root;
		}

		MalwareScanResult res = null;
		try
		{
			res = await UsbMalwareScanner.ScanDriveAsync(root);
		}
		catch (Exception ex)
		{
			res = new MalwareScanResult { DriveRoot = root, Summary = "Scan failed: " + ex.Message, Detail = ex.Message };
		}
		finally
		{
			lock (gate)
			{
				TrackedDrive td = drives.FirstOrDefault(x => x.Key == driveKey);
				if (td != null)
				{
					td.ScanRunning = false;
					if (res != null)
					{
						td.ScanSummary = res.Summary;
						td.ScanDetail = res.Detail;
						td.ScanThreat = res.ThreatFound;
					}
				}
			}
		}
		return res;
	}

	public string SafeEjectDrive(string driveKey)
	{
		string pnp = "";
		string label = "";
		lock (gate)
		{
			TrackedDrive td = drives.FirstOrDefault(x => x.Key == driveKey);
			if (td == null) return "Drive not found.";
			pnp = td.Key;
			label = !string.IsNullOrEmpty(td.Letters) ? td.Letters : td.Model;
		}
		try
		{
			if (CM_Locate_DevNodeW(out uint cur, pnp, 0) != 0)
				return "Could not locate device node for " + label;
			// Walk up to the USB device node (one level above USBSTOR/SCSI)
			uint ejectNode = cur;
			StringBuilder sb = new StringBuilder(512);
			for (int i = 0; i < 4; i++)
			{
				if (CM_Get_Parent(out uint parent, cur, 0) != 0 || parent == 0) break;
				sb.Clear();
				if (CM_Get_Device_IDW(parent, sb, sb.Capacity, 0) == 0)
				{
					string id = sb.ToString();
					if (id.StartsWith("USB\\", StringComparison.OrdinalIgnoreCase))
					{
						ejectNode = parent;
						break;
					}
				}
				cur = parent;
			}
			StringBuilder veto = new StringBuilder(260);
			int cr = CM_Request_Device_EjectW(ejectNode, out int vetoType, veto, veto.Capacity, 0);
			if (cr == 0 && vetoType == 0)
				return "Safely ejected " + label;
			string vName = veto.ToString().Trim();
			return "Eject blocked" + (string.IsNullOrEmpty(vName) ? " (drive in use)" : (": " + vName));
		}
		catch (Exception ex)
		{
			return "Eject failed: " + ex.Message;
		}
	}

	private static Dictionary<int, int> ReadSmartTemperatures()
	{
		Dictionary<int, int> temps = new Dictionary<int, int>();
		try
		{
			ManagementScope scope = new ManagementScope(@"\\.\root\Microsoft\Windows\Storage");
			scope.Connect();
			using ManagementObjectSearcher s = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT DeviceId, Temperature FROM MSFT_StorageReliabilityCounter"));
			foreach (ManagementObject obj in s.Get())
			{
				using (obj)
				{
					string idStr = Convert.ToString(obj["DeviceId"]);
					if (int.TryParse(idStr, out int idx) && obj["Temperature"] != null)
					{
						int t = Convert.ToInt32(obj["Temperature"]);
						if (t > 0 && t < 120) temps[idx] = t;
					}
				}
			}
		}
		catch
		{
		}
		return temps;
	}

	private static bool InspectUsbAncestry(string pnpId, out string protocol, out string usbId)
	{
		protocol = "USB";
		usbId = "";
		if (string.IsNullOrEmpty(pnpId))
		{
			return false;
		}
		bool isUsb = pnpId.IndexOf("USB", StringComparison.OrdinalIgnoreCase) >= 0;
		bool isScsi = pnpId.StartsWith("SCSI\\", StringComparison.OrdinalIgnoreCase);
		bool isUsbStor = pnpId.StartsWith("USBSTOR\\", StringComparison.OrdinalIgnoreCase);
		if (isUsbStor)
		{
			protocol = "BOT";
		}

		Match mSelf = VidPidRx.Match(pnpId);
		if (mSelf.Success)
		{
			usbId = (mSelf.Groups[1].Value + ":" + mSelf.Groups[2].Value).ToUpperInvariant();
		}

		try
		{
			if (CM_Locate_DevNodeW(out uint cur, pnpId, 0) == 0)
			{
				StringBuilder sb = new StringBuilder(512);
				for (int i = 0; i < 6; i++)
				{
					if (CM_Get_Parent(out uint parent, cur, 0) != 0 || parent == 0)
					{
						break;
					}
					sb.Clear();
					if (CM_Get_Device_IDW(parent, sb, sb.Capacity, 0) == 0)
					{
						string id = sb.ToString();
						if (id.StartsWith("USB\\", StringComparison.OrdinalIgnoreCase) ||
							id.StartsWith("USBSTOR\\", StringComparison.OrdinalIgnoreCase))
						{
							isUsb = true;
							if (isScsi)
							{
								protocol = "UASP";
							}
							else if (id.StartsWith("USBSTOR\\", StringComparison.OrdinalIgnoreCase))
							{
								protocol = "BOT";
							}
						}
						if (string.IsNullOrEmpty(usbId))
						{
							Match m = VidPidRx.Match(id);
							if (m.Success)
							{
								usbId = (m.Groups[1].Value + ":" + m.Groups[2].Value).ToUpperInvariant();
							}
						}
					}
					cur = parent;
				}
			}
		}
		catch
		{
		}
		return isUsb;
	}

	private static string FormatCapacity(ulong bytes)
	{
		if (bytes == 0)
		{
			return "";
		}
		double gb = bytes / (1024.0 * 1024.0 * 1024.0);
		if (gb >= 1024.0)
		{
			return (gb / 1024.0).ToString("0.00") + " TB";
		}
		if (gb >= 10.0)
		{
			return gb.ToString("0") + " GB";
		}
		return gb.ToString("0.0") + " GB";
	}

	public static string FormatSpeed(double bytesPerSec)
	{
		if (bytesPerSec <= 0.5)
		{
			return "0.0 MB/s";
		}
		if (bytesPerSec < 1024.0)
		{
			return bytesPerSec.ToString("0") + " B/s";
		}
		if (bytesPerSec < 1024.0 * 1024.0)
		{
			return (bytesPerSec / 1024.0).ToString("0.0") + " KB/s";
		}
		if (bytesPerSec < 1024.0 * 1024.0 * 1024.0)
		{
			return (bytesPerSec / (1024.0 * 1024.0)).ToString("0.0") + " MB/s";
		}
		return (bytesPerSec / (1024.0 * 1024.0 * 1024.0)).ToString("0.00") + " GB/s";
	}

	private static Tuple<string, string> GetDriveLetters(string deviceId)
	{
		List<string> letters = new List<string>();
		string firstRoot = "";
		try
		{
			string escaped = deviceId.Replace("\\", "\\\\");
			using ManagementObjectSearcher partSearcher = new ManagementObjectSearcher(
				"ASSOCIATORS OF {Win32_DiskDrive.DeviceID='" + escaped + "'} WHERE AssocClass=Win32_DiskDriveToDiskPartition");
			foreach (ManagementObject part in partSearcher.Get())
			{
				using (part)
				{
					string partId = Convert.ToString(part["DeviceID"]);
					if (string.IsNullOrEmpty(partId))
					{
						continue;
					}
					using ManagementObjectSearcher ldSearcher = new ManagementObjectSearcher(
						"ASSOCIATORS OF {Win32_DiskPartition.DeviceID='" + partId.Replace("'", "\\'") + "'} WHERE AssocClass=Win32_LogicalDiskToPartition");
					foreach (ManagementObject ld in ldSearcher.Get())
					{
						using (ld)
						{
							string name = Convert.ToString(ld["DeviceID"]);
							string vol = Convert.ToString(ld["VolumeName"]);
							if (!string.IsNullOrEmpty(name))
							{
								if (string.IsNullOrEmpty(firstRoot))
								{
									firstRoot = name + "\\";
								}
								letters.Add(string.IsNullOrEmpty(vol) ? name : (name + " (" + vol + ")"));
							}
						}
					}
				}
			}
		}
		catch
		{
		}
		return Tuple.Create(string.Join(", ", letters), firstRoot);
	}

	private static string[] GetPhysicalDiskInstances()
	{
		try
		{
			PerformanceCounterCategory cat = new PerformanceCounterCategory("PhysicalDisk");
			return cat.GetInstanceNames();
		}
		catch
		{
			return Array.Empty<string>();
		}
	}

	private static string FindInstance(string[] instances, int diskIndex)
	{
		string prefix = diskIndex.ToString();
		foreach (string inst in instances)
		{
			if (inst == prefix || inst.StartsWith(prefix + " ", StringComparison.Ordinal))
			{
				return inst;
			}
		}
		return "";
	}

	public void SetScan(Scan scan)
	{
		lock (gate)
		{
			lastScan = scan;
			CorrelateLocked();
		}
	}

	private void CorrelateLocked()
	{
		if (lastScan == null)
		{
			return;
		}
		List<Tuple<Controller, Port>> allPorts = new List<Tuple<Controller, Port>>();
		foreach (Controller c in lastScan.Controllers)
		{
			foreach (Port p in c.All.Where(x => x.Status == 1 && !x.Hub))
			{
				allPorts.Add(Tuple.Create(c, p));
			}
		}
		HashSet<string> usedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (TrackedDrive d in drives)
		{
			d.PortPath = "";
			d.ControllerKey = "";
			d.LinkSpeed = "";
			if (string.IsNullOrEmpty(d.UsbId))
			{
				continue;
			}
			Tuple<Controller, Port> match = allPorts.FirstOrDefault(cp =>
				cp.Item2.Id.Equals(d.UsbId, StringComparison.OrdinalIgnoreCase) && !usedPaths.Contains(cp.Item2.Path))
				?? allPorts.FirstOrDefault(cp => cp.Item2.Id.Equals(d.UsbId, StringComparison.OrdinalIgnoreCase));
			if (match != null)
			{
				usedPaths.Add(match.Item2.Path);
				d.PortPath = match.Item2.Path ?? "";
				d.ControllerKey = match.Item1.Key ?? "";
				d.LinkSpeed = match.Item2.Speed ?? "";
			}
		}
	}

	private static string ComputeCableGrade(TrackedDrive d)
	{
		double peakMB = d.PeakWriteBps / (1024.0 * 1024.0);
		if (d.LinkSpeed == "SuperSpeed+" && (d.Protocol == "UASP" || peakMB >= 350.0)) return "A+";
		if (d.LinkSpeed == "SuperSpeed+" || (d.LinkSpeed == "SuperSpeed" && d.Protocol == "UASP") || peakMB >= 150.0) return "A";
		if (d.LinkSpeed == "SuperSpeed" || peakMB >= 60.0) return d.Protocol == "BOT" ? "C" : "B";
		if (d.LinkSpeed == "High" || (peakMB >= 15.0 && peakMB < 50.0)) return "D";
		if (d.LinkSpeed == "Full" || d.LinkSpeed == "Low") return "F";
		return d.Protocol == "UASP" ? "A" : "B";
	}

	private static string ReadWriteCachePolicy(string pnpId)
	{
		if (string.IsNullOrEmpty(pnpId)) return "Quick Removal";
		try
		{
			using RegistryKey k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\" + pnpId + @"\Device Parameters\Disk", false);
			if (k != null)
			{
				object v = k.GetValue("UserWriteCacheSetting");
				if (v != null && Convert.ToInt32(v) == 1)
				{
					return "Write Cache ON";
				}
			}
		}
		catch
		{
		}
		return "Quick Removal";
	}

	public async Task<string> RunCapacityCheckAsync(string driveKey)
	{
		string root = "";
		lock (gate)
		{
			TrackedDrive td = drives.FirstOrDefault(x => x.Key == driveKey);
			if (td == null) return "Drive not found.";
			if (td.BenchRunning) return "Test already running.";
			if (string.IsNullOrEmpty(td.FirstRoot)) return "Drive has no mounted drive letter.";
			root = td.FirstRoot;
			td.BenchRunning = true;
			td.VerifySummary = "Checking drive integrity…";
		}

		string res = "";
		try
		{
			res = await Task.Run(() => ExecuteCapacityCheck(root));
		}
		catch (Exception ex)
		{
			res = "Verify failed: " + ex.Message;
		}
		finally
		{
			lock (gate)
			{
				TrackedDrive td = drives.FirstOrDefault(x => x.Key == driveKey);
				if (td != null)
				{
					td.BenchRunning = false;
					td.VerifySummary = res;
				}
			}
		}
		return res;
	}

	private static string ExecuteCapacityCheck(string root)
	{
		DriveInfo di = new DriveInfo(root);
		if (!di.IsReady) return "Drive not ready";
		const int chunkMB = 4;
		const int chunks = 8; // 32 MB multi-block SHA-256 integrity pass
		long needed = (long)chunkMB * chunks * 1024L * 1024L;
		if (di.AvailableFreeSpace < needed + 16L * 1024L * 1024L)
			return "Need ≥48 MB free";

		string tempDir = Path.Combine(root, ".ioflint_chk_" + Guid.NewGuid().ToString("N").Substring(0, 6));
		Directory.CreateDirectory(tempDir);
		byte[][] expectedHashes = new byte[chunks][];
		byte[] buf = new byte[chunkMB * 1024 * 1024];

		try
		{
			using SHA256 sha = SHA256.Create();
			for (int i = 0; i < chunks; i++)
			{
				// Deterministic unique high-entropy pattern per block
				Random rng = new Random(10007 + i * 7919);
				rng.NextBytes(buf);
				expectedHashes[i] = sha.ComputeHash(buf);
				string fp = Path.Combine(tempDir, "blk_" + i + ".bin");
				using FileStream fs = new FileStream(fp, FileMode.Create, FileAccess.Write, FileShare.None, 1024 * 1024, FileOptions.WriteThrough);
				fs.Write(buf, 0, buf.Length);
				fs.Flush(true);
			}

			int corrupted = 0;
			for (int i = 0; i < chunks; i++)
			{
				string fp = Path.Combine(tempDir, "blk_" + i + ".bin");
				using FileStream fs = new FileStream(fp, FileMode.Open, FileAccess.Read, FileShare.None, 1024 * 1024, FileOptions.SequentialScan);
				int readTotal = 0;
				while (readTotal < buf.Length)
				{
					int r = fs.Read(buf, readTotal, buf.Length - readTotal);
					if (r <= 0) break;
					readTotal += r;
				}
				if (readTotal != buf.Length || !sha.ComputeHash(buf).SequenceEqual(expectedHashes[i]))
				{
					corrupted++;
				}
			}
			return corrupted == 0
				? "Integrity OK (32 MB SHA-256 verified)"
				: ("⚠ CORRUPTION DETECTED (" + corrupted + "/" + chunks + " blocks failed — possible fake drive!)");
		}
		finally
		{
			try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true); } catch { }
		}
	}

	private static string DetectBottleneck(TrackedDrive d)
	{
		if (d.LinkSpeed == "High" || d.LinkSpeed == "Full" || d.LinkSpeed == "Low")
		{
			if (d.Protocol == "UASP" || d.SizeBytes >= 30UL * 1024UL * 1024UL * 1024UL || d.PeakWriteBps >= 22.0 * 1024.0 * 1024.0)
			{
				return "USB 2.0 Bottleneck";
			}
		}
		if (d.Protocol == "BOT" && (d.LinkSpeed == "SuperSpeed" || d.LinkSpeed == "SuperSpeed+"))
		{
			return "BOT Mode (No UASP)";
		}
		return "";
	}


	public async Task<string> RunQuickBenchmarkAsync(string driveKey)
	{
		string root = "";
		lock (gate)
		{
			TrackedDrive td = drives.FirstOrDefault(x => x.Key == driveKey);
			if (td == null)
			{
				return "Drive not found.";
			}
			if (td.BenchRunning)
			{
				return "Benchmark already running.";
			}
			if (string.IsNullOrEmpty(td.FirstRoot))
			{
				return "Drive has no mounted drive letter.";
			}
			root = td.FirstRoot;
			td.BenchRunning = true;
			td.BenchSummary = "Benchmarking…";
		}

		string summary = "";
		try
		{
			summary = await Task.Run(() => ExecuteBenchmark(root));
		}
		catch (Exception ex)
		{
			summary = "Bench failed: " + ex.Message;
		}
		finally
		{
			lock (gate)
			{
				TrackedDrive td = drives.FirstOrDefault(x => x.Key == driveKey);
				if (td != null)
				{
					td.BenchRunning = false;
					td.BenchSummary = summary;
				}
			}
		}
		return summary;
	}

	private static string ExecuteBenchmark(string root)
	{
		DriveInfo di = new DriveInfo(root);
		if (!di.IsReady)
		{
			return "Drive not ready";
		}
		const long seqBytes = 64L * 1024L * 1024L; // 64 MB quick sequential test
		if (di.AvailableFreeSpace < seqBytes * 2)
		{
			return "Need ≥128 MB free";
		}

		string tempFile = Path.Combine(root, ".ioflint_bench_" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".tmp");
		byte[] block = new byte[1024 * 1024];
		new Random(42).NextBytes(block);

		try
		{
			// 1. Sequential Write (WriteThrough bypasses OS lazy-write buffering)
			Stopwatch sw = Stopwatch.StartNew();
			using (FileStream fs = new FileStream(tempFile, FileMode.Create, FileAccess.Write, FileShare.None, block.Length, FileOptions.WriteThrough))
			{
				for (int i = 0; i < 64; i++)
				{
					fs.Write(block, 0, block.Length);
				}
				fs.Flush(true);
			}
			sw.Stop();
			double seqW = 64.0 / Math.Max(0.01, sw.Elapsed.TotalSeconds);

			// 2. Sequential Read
			sw.Restart();
			using (FileStream fs = new FileStream(tempFile, FileMode.Open, FileAccess.Read, FileShare.None, block.Length, FileOptions.SequentialScan))
			{
				while (fs.Read(block, 0, block.Length) > 0)
				{
				}
			}
			sw.Stop();
			double seqR = 64.0 / Math.Max(0.01, sw.Elapsed.TotalSeconds);

			// 3. 4K Random Write (512 blocks = 2 MB)
			byte[] small = new byte[4096];
			new Random(99).NextBytes(small);
			Random rng = new Random(7);
			sw.Restart();
			using (FileStream fs = new FileStream(tempFile, FileMode.Open, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
			{
				for (int i = 0; i < 512; i++)
				{
					long pos = (long)rng.Next(0, 16000) * 4096L;
					fs.Seek(pos, SeekOrigin.Begin);
					fs.Write(small, 0, small.Length);
				}
				fs.Flush(true);
			}
			sw.Stop();
			double rnd4kW = 2.0 / Math.Max(0.005, sw.Elapsed.TotalSeconds);

			return string.Format(CultureInfo.InvariantCulture, "Bench: Seq W {0:0.0} / R {1:0.0} MB/s · 4K W {2:0.0} MB/s", seqW, seqR, rnd4kW);
		}
		finally
		{
			try
			{
				if (File.Exists(tempFile))
				{
					File.Delete(tempFile);
				}
			}
			catch
			{
			}
		}
	}

	public void RefreshDrives()
	{
		if (disposed)
		{
			return;
		}
		List<TrackedDrive> discovered = new List<TrackedDrive>();
		string note = "";
		bool fallback = false;
		try
		{
			string[] instances = GetPhysicalDiskInstances();
			if (instances.Length == 0)
			{
				fallback = true;
			}

			Dictionary<int, int> smartTemps = ReadSmartTemperatures();
			using ManagementObjectSearcher searcher = new ManagementObjectSearcher(
				"SELECT DeviceID, Index, Model, Size, InterfaceType, PNPDeviceID, Status FROM Win32_DiskDrive");
			foreach (ManagementObject obj in searcher.Get())
			{
				using (obj)
				{
					string iface = Convert.ToString(obj["InterfaceType"]) ?? "";
					string pnp = Convert.ToString(obj["PNPDeviceID"]) ?? "";
					bool isUsb = InspectUsbAncestry(pnp, out string protocol, out string usbId)
						|| iface.Equals("USB", StringComparison.OrdinalIgnoreCase);
					if (!isUsb)
					{
						continue;
					}
					int idx = Convert.ToInt32(obj["Index"]);
					string devId = Convert.ToString(obj["DeviceID"]) ?? "";
					string model = (Convert.ToString(obj["Model"]) ?? "USB Storage").Trim();
					ulong sizeBytes = 0;
					try
					{
						if (obj["Size"] != null)
						{
							sizeBytes = Convert.ToUInt64(obj["Size"]);
						}
					}
					catch
					{
					}
					Tuple<string, string> letterInfo = GetDriveLetters(devId);
					string key = !string.IsNullOrEmpty(pnp) ? pnp : ("DISK_" + idx);
					string instName = fallback ? "" : FindInstance(instances, idx);

					TrackedDrive td = new TrackedDrive
					{
						Key = key,
						DiskIndex = idx,
						Model = model,
						Letters = letterInfo.Item1,
						FirstRoot = letterInfo.Item2,
						Capacity = FormatCapacity(sizeBytes),
						SizeBytes = sizeBytes,
						InterfaceType = iface.Equals("USB", StringComparison.OrdinalIgnoreCase) ? "USB" : ("USB (" + iface + ")"),
						Protocol = protocol,
						UsbId = usbId,
						InstanceName = instName,
						TempC = smartTemps.TryGetValue(idx, out int tc) ? tc : -1,
						SmartHealth = Convert.ToString(obj["Status"]) ?? "",
						WriteCachePolicy = ReadWriteCachePolicy(pnp)
					};
					discovered.Add(td);
				}
			}
		}
		catch (Exception ex)
		{
			note = "Drive scan: " + ex.Message;
		}

		lock (gate)
		{
			if (disposed)
			{
				return;
			}
			Dictionary<string, TrackedDrive> existing = drives.ToDictionary(d => d.Key, d => d, StringComparer.OrdinalIgnoreCase);
			List<TrackedDrive> nextList = new List<TrackedDrive>();

			foreach (TrackedDrive d in discovered.OrderBy(x => x.DiskIndex))
			{
				if (existing.TryGetValue(d.Key, out TrackedDrive prev))
				{
					d.PeakWriteBps = prev.PeakWriteBps;
					d.History = prev.History;
					d.WriteBps = prev.WriteBps;
					d.ReadBps = prev.ReadBps;
					d.BenchSummary = prev.BenchSummary;
					d.VerifySummary = prev.VerifySummary;
					d.ScanSummary = prev.ScanSummary;
					d.ScanDetail = prev.ScanDetail;
					d.ScanThreat = prev.ScanThreat;
					d.ScanRunning = prev.ScanRunning;
					d.BenchRunning = prev.BenchRunning;
					if (!fallback && !string.IsNullOrEmpty(d.InstanceName) && d.InstanceName == prev.InstanceName && prev.WriteCounter != null)
					{
						d.WriteCounter = prev.WriteCounter;
						d.ReadCounter = prev.ReadCounter;
						prev.WriteCounter = null;
						prev.ReadCounter = null;
					}
				}

				if (!fallback && d.WriteCounter == null && !string.IsNullOrEmpty(d.InstanceName))
				{
					try
					{
						d.WriteCounter = new PerformanceCounter("PhysicalDisk", "Disk Write Bytes/sec", d.InstanceName, true);
						d.ReadCounter = new PerformanceCounter("PhysicalDisk", "Disk Read Bytes/sec", d.InstanceName, true);
						d.WriteCounter.NextValue();
						d.ReadCounter.NextValue();
					}
					catch
					{
						d.WriteCounter?.Dispose();
						d.ReadCounter?.Dispose();
						d.WriteCounter = null;
						d.ReadCounter = null;
						fallback = true;
					}
				}
				nextList.Add(d);
			}

			foreach (TrackedDrive old in drives)
			{
				old.WriteCounter?.Dispose();
				old.ReadCounter?.Dispose();
			}
			drives.Clear();
			drives.AddRange(nextList);
			useWmiFallback = fallback;
			lastNote = note;
			initialized = true;
			CorrelateLocked();
		}
	}

	private void SampleWmiLocked()
	{
		try
		{
			Dictionary<int, Tuple<double, double>> map = new Dictionary<int, Tuple<double, double>>();
			using ManagementObjectSearcher searcher = new ManagementObjectSearcher(
				"SELECT Name, DiskWriteBytesPersec, DiskReadBytesPersec FROM Win32_PerfFormattedData_PerfDisk_PhysicalDisk");
			foreach (ManagementObject obj in searcher.Get())
			{
				using (obj)
				{
					string name = Convert.ToString(obj["Name"]) ?? "";
					if (name == "_Total" || string.IsNullOrEmpty(name))
					{
						continue;
					}
					string first = name.Split(' ')[0];
					if (int.TryParse(first, out int idx))
					{
						double w = Convert.ToDouble(obj["DiskWriteBytesPersec"] ?? 0);
						double r = Convert.ToDouble(obj["DiskReadBytesPersec"] ?? 0);
						map[idx] = Tuple.Create(w, r);
					}
				}
			}
			foreach (TrackedDrive d in drives)
			{
				if (map.TryGetValue(d.DiskIndex, out Tuple<double, double> v))
				{
					d.WriteBps = v.Item1;
					d.ReadBps = v.Item2;
				}
				else
				{
					d.WriteBps = 0;
					d.ReadBps = 0;
				}
			}
		}
		catch
		{
		}
	}

	public UsbSpeedSnapshot Sample()
	{
		if (!initialized)
		{
			RefreshDrives();
		}

		bool needRefresh = false;
		UsbSpeedSnapshot snap = new UsbSpeedSnapshot();

		lock (gate)
		{
			if (disposed)
			{
				return snap;
			}
			snap.Ready = initialized;
			snap.Note = lastNote;

			if (useWmiFallback && drives.Count > 0)
			{
				SampleWmiLocked();
			}
			else
			{
				foreach (TrackedDrive d in drives)
				{
					if (d.WriteCounter != null && d.ReadCounter != null)
					{
						try
						{
							d.WriteBps = Math.Max(0.0, d.WriteCounter.NextValue());
							d.ReadBps = Math.Max(0.0, d.ReadCounter.NextValue());
						}
						catch
						{
							d.WriteBps = 0;
							d.ReadBps = 0;
							needRefresh = true;
						}
					}
					else
					{
						d.WriteBps = 0;
						d.ReadBps = 0;
					}
				}
			}

			string ts = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff");
			foreach (TrackedDrive d in drives)
			{
				if (d.WriteBps > d.PeakWriteBps)
				{
					d.PeakWriteBps = d.WriteBps;
				}
				d.History.Enqueue(d.WriteBps);
				while (d.History.Count > 60)
				{
					d.History.Dequeue();
				}
				snap.TotalWriteBps += d.WriteBps;
				snap.TotalReadBps += d.ReadBps;

				if (!string.IsNullOrEmpty(d.ControllerKey))
				{
					snap.ControllerWriteBps[d.ControllerKey] =
						(snap.ControllerWriteBps.TryGetValue(d.ControllerKey, out double cw) ? cw : 0.0) + d.WriteBps;
					snap.ControllerReadBps[d.ControllerKey] =
						(snap.ControllerReadBps.TryGetValue(d.ControllerKey, out double cr) ? cr : 0.0) + d.ReadBps;
				}


				snap.Drives.Add(new UsbDriveSpeed
				{
					Key = d.Key,
					DiskIndex = d.DiskIndex,
					Model = d.Model,
					Letters = d.Letters,
					FirstRoot = d.FirstRoot,
					Capacity = d.Capacity,
					SizeBytes = d.SizeBytes,
					InterfaceType = d.InterfaceType,
					Protocol = d.Protocol,
					UsbId = d.UsbId,
					PortPath = d.PortPath,
					ControllerKey = d.ControllerKey,
					LinkSpeed = d.LinkSpeed,
					Bottleneck = DetectBottleneck(d),
					BenchSummary = d.BenchSummary,
					TempC = d.TempC,
					SmartHealth = d.SmartHealth,
					CableGrade = ComputeCableGrade(d),
					WriteCachePolicy = d.WriteCachePolicy,
					VerifySummary = d.VerifySummary,
					ScanSummary = d.ScanSummary,
					ScanDetail = d.ScanDetail,
					ScanThreat = d.ScanThreat,
					ScanRunning = d.ScanRunning,
					BenchRunning = d.BenchRunning,
					WriteBps = d.WriteBps,
					ReadBps = d.ReadBps,
					PeakWriteBps = d.PeakWriteBps,
					History = d.History.ToArray()
				});
			}
		}

		if (needRefresh)
		{
			RefreshDrives();
		}
		return snap;
	}

	public void Dispose()
	{
		lock (gate)
		{
			if (disposed)
			{
				return;
			}
			disposed = true;
			foreach (TrackedDrive d in drives)
			{
				d.WriteCounter?.Dispose();
				d.ReadCounter?.Dispose();
			}
			drives.Clear();
		}
	}
}
