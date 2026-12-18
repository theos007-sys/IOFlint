using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

internal class Reader
{
	private struct PropertyKey
	{
		public Guid Key;

		public uint Number;
	}

	private const string CM = "cfgmgr32.dll";

	private Scan scan = new Scan();

	[DllImport("powrprof.dll")]
	private static extern uint PowerGetActiveScheme(IntPtr root, out IntPtr scheme);

	[DllImport("powrprof.dll")]
	private static extern uint PowerReadACValueIndex(IntPtr root, IntPtr scheme, ref Guid group, ref Guid setting, out uint value);

	[DllImport("kernel32.dll")]
	private static extern IntPtr LocalFree(IntPtr memory);

	private static string SuspendStatus()
	{
		if (PowerGetActiveScheme(IntPtr.Zero, out var scheme) != 0)
		{
			return "Unknown";
		}
		try
		{
			Guid group = new Guid("2a737441-1930-4402-8d77-b2bebba308a3");
			Guid setting = new Guid("48e6b7a6-50f5-4782-a5d4-53bb8f07e226");
			if (PowerReadACValueIndex(IntPtr.Zero, scheme, ref group, ref setting, out var value) == 0 && value <= 1)
			{
				return (value == 1) ? "Enabled" : "Disabled";
			}
			return "Unknown";
		}
		finally
		{
			LocalFree(scheme);
		}
	}

	[DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
	private static extern int CM_Get_Device_Interface_List_SizeW(out int n, ref Guid g, string id, int flags);

	[DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
	private static extern int CM_Get_Device_Interface_ListW(ref Guid g, string id, [Out] char[] data, int n, int flags);

	[DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
	private static extern int CM_Locate_DevNodeW(out uint node, string id, int flags);

	[DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
	private static extern int CM_Get_DevNode_Registry_PropertyW(uint node, int prop, out uint type, [Out] byte[] data, ref int size, int flags);

	[DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
	private static extern int CM_Get_Device_IDW(uint node, StringBuilder b, int n, int flags);

	[DllImport("cfgmgr32.dll")]
	private static extern int CM_Get_Parent(out uint parent, uint node, int flags);

	[DllImport("cfgmgr32.dll")]
	private static extern int CM_Get_Child(out uint child, uint node, int flags);

	[DllImport("cfgmgr32.dll")]
	private static extern int CM_Get_Sibling(out uint next, uint node, int flags);

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	private static extern SafeFileHandle CreateFileW(string path, uint access, int share, IntPtr sa, int creation, int flags, IntPtr template);

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern bool DeviceIoControl(SafeFileHandle h, uint code, byte[] input, int ni, [Out] byte[] output, int no, out int got, IntPtr overlap);

	private static byte[] Prop(uint dev, int key)
	{
		int size = 8192;
		byte[] array = new byte[size];
		if (CM_Get_DevNode_Registry_PropertyW(dev, key, out var _, array, ref size, 0) != 0)
		{
			return new byte[0];
		}
		Array.Resize(ref array, size);
		return array;
	}

	private static string Text(uint dev, int key)
	{
		string @string = Encoding.Unicode.GetString(Prop(dev, key));
		char[] trimChars = new char[1];
		return @string.TrimEnd(trimChars).Replace('\0', ' ');
	}

	private static int Num(uint dev, int key)
	{
		byte[] array = Prop(dev, key);
		if (array.Length >= 4)
		{
			return BitConverter.ToInt32(array, 0);
		}
		return -1;
	}

	private static string Id(uint node)
	{
		StringBuilder stringBuilder = new StringBuilder(1024);
		if (CM_Get_Device_IDW(node, stringBuilder, 1024, 0) != 0)
		{
			return "";
		}
		return stringBuilder.ToString().ToUpperInvariant();
	}

	private static string Title(uint node)
	{
		string text = Text(node, 13);
		if (!(text != ""))
		{
			return Text(node, 1);
		}
		return text;
	}

	private static IEnumerable<uint> Children(uint n)
	{
		if (CM_Get_Child(out var c, n, 0) != 0)
		{
			yield break;
		}
		for (int i = 0; i < 512; i++)
		{
			yield return c;
			if (CM_Get_Sibling(out var next, c, 0) == 0)
			{
				c = next;
				continue;
			}
			break;
		}
	}

	private static IEnumerable<uint> Functions(uint node, int depth)
	{
		if (depth > 5)
		{
			yield break;
		}
		foreach (uint x in Children(node))
		{
			if (Id(x).StartsWith("USB\\VID_") && !Id(x).Contains("&MI_"))
			{
				continue;
			}
			yield return x;
			foreach (uint item in Functions(x, depth + 1))
			{
				yield return item;
			}
		}
	}

	private static void Classify(Controller c, uint dev)
	{
		string text = Id(dev);
		Match match = Regex.Match(text, "VEN_([A-F0-9]{4})&DEV_([A-F0-9]{4})");
		if (match.Success)
		{
			c.PciId = match.Groups[1].Value + ":" + match.Groups[2].Value;
		}
		if (!text.StartsWith("PCI\\"))
		{
			return;
		}
		int num = Num(dev, 22);
		int num2 = Num(dev, 29);
		int num3 = num2 >> 16;
		if (num < 0 || num2 < 0)
		{
			return;
		}
		c.Location = $"{num:X2}:{num3:X2}.{num2 & 0xFFFF}";
		uint node = dev;
		int num4 = 0;
		bool flag = false;
		bool flag2 = false;
		for (int i = 0; i < 16; i++)
		{
			if (CM_Get_Parent(out var parent, node, 0) != 0)
			{
				break;
			}
			node = parent;
			string text2 = Id(parent);
			if (!text2.StartsWith("PCI\\"))
			{
				break;
			}
			num4++;
			if (text2.Contains("VEN_8086") && Num(parent, 22) == 0)
			{
				int num5 = Num(parent, 29) >> 16;
				flag = flag || (num5 >= 27 && num5 <= 29);
				flag2 = flag2 || num5 == 1 || num5 == 6 || num5 == 7;
			}
		}
		string text3 = c.Location + " · " + num4 + " PCI bridge(s)";
		c.Basis = text3 + " · unclassified";
		if (text.Contains("VEN_8086") && num == 0 && num3 == 20)
		{
			c.Classify("Chipset (PCH)", 60, text3 + " · Intel 00:14");
		}
		else if (text.Contains("VEN_8086") && num == 0 && num3 == 13)
		{
			c.Classify("CPU Direct", 100, text3 + " · Intel 00:0D");
		}
		else if (text.Contains("VEN_1022") && Regex.IsMatch(text, "DEV_(43B9|43BA|43BB|43BC|43D5|43EE|43F7)"))
		{
			c.Classify("Chipset (PCH)", 60, text3 + " · AMD chipset ID");
		}
		else if (text.Contains("VEN_1022") && Regex.IsMatch(text, "DEV_(145C|15E0|15E1|149C|1639|161D|161E|15B6|15B7|15C0|15C1)") && num4 <= 1)
		{
			c.Classify("CPU Direct", 100, text3 + " · likely AMD integrated");
		}
		else if (flag)
		{
			c.Classify("Discrete Controller (Chipset Lanes)", 50, text3 + " · likely Intel PCH bridge");
		}
		else if (flag2)
		{
			c.Classify("Discrete Controller (CPU Lanes)", 85, text3 + " · likely Intel CPU bridge");
		}
	}

	public static string Normalize(string s)
	{
		return (s ?? "").TrimStart('\\', '?', '.');
	}

	private static SafeFileHandle Open(string name)
	{
		string path = "\\\\.\\" + Normalize(name);
		SafeFileHandle safeFileHandle = CreateFileW(path, 1073741824u, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
		if (!safeFileHandle.IsInvalid)
		{
			return safeFileHandle;
		}
		safeFileHandle.Dispose();
		return CreateFileW(path, 0u, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
	}

	private static void Put(byte[] b, int off, int val)
	{
		Buffer.BlockCopy(BitConverter.GetBytes(val), 0, b, off, 4);
	}

	private static byte[] Query(SafeFileHandle h, int command, int index, int min)
	{
		int num = ((command == 279) ? 16 : 4096);
		byte[] array = new byte[num];
		byte[] array2 = new byte[num];
		Put(array, 0, index);
		if (command == 279)
		{
			Put(array, 4, 16);
			Put(array, 8, 4);
		}
		if (!DeviceIoControl(h, (uint)(2228224 + command * 4), array, num, array2, num, out var got, IntPtr.Zero) || got < min)
		{
			return null;
		}
		Array.Resize(ref array2, Math.Min(num, got));
		return array2;
	}

	private static string Wide(byte[] b, int at)
	{
		if (b == null || b.Length <= at)
		{
			return "";
		}
		string @string = Encoding.Unicode.GetString(b, at, (b.Length - at) & -2);
		char[] separator = new char[1];
		return @string.Split(separator)[0];
	}

	private static int MaxPower(SafeFileHandle h, int index, bool super, out bool? selfPowered)
	{
		selfPowered = null;
		byte[] array = new byte[21];
		byte[] array2 = new byte[21];
		Put(array, 0, index);
		array[4] = 128;
		array[5] = 6;
		array[7] = 2;
		array[10] = 9;
		if (!DeviceIoControl(h, 2229264u, array, 21, array2, 21, out var got, IntPtr.Zero) || got < 21 || array2[13] != 2)
		{
			return -1;
		}
		selfPowered = (array2[19] & 0x40) != 0;
		return array2[20] * (super ? 8 : 2);
	}

	private static readonly List<Tuple<string, string, bool>> audioCache = new List<Tuple<string, string, bool>>();
	private static DateTime audioCacheAt = DateTime.MinValue;

	private static void RefreshAudioCacheIfStale()
	{
		if ((DateTime.UtcNow - audioCacheAt).TotalSeconds < 6.0) return;
		audioCache.Clear();
		audioCacheAt = DateTime.UtcNow;
		string[] roots =
		{
			@"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render",
			@"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Capture"
		};
		foreach (string root in roots)
		{
			bool isCapture = root.EndsWith("Capture", StringComparison.OrdinalIgnoreCase);
			try
			{
				using RegistryKey rk = Registry.LocalMachine.OpenSubKey(root);
				if (rk == null) continue;
				foreach (string sub in rk.GetSubKeyNames())
				{
					try
					{
						using RegistryKey dev = rk.OpenSubKey(sub);
						if (dev == null) continue;
						object st = dev.GetValue("DeviceState");
						if (st == null || Convert.ToInt32(st) != 1) continue; // Active endpoints only
						using RegistryKey props = dev.OpenSubKey("Properties");
						if (props == null) continue;
						string friendly = Convert.ToString(props.GetValue("{b3f8fa53-0004-438e-9003-51a46e139bfc},6") ?? "");
						string desc = Convert.ToString(props.GetValue("{a45c254e-df1c-4efd-8020-67d146a850e0},2") ?? "");
						string combined = (friendly + " " + desc).Trim();
						if (string.IsNullOrEmpty(combined)) continue;
						byte[] fmt = props.GetValue("{f19f064d-082c-4e27-bc73-6882a1bb8e4c},0") as byte[];
						if (fmt != null && fmt.Length >= 24)
						{
							int ch = BitConverter.ToUInt16(fmt, 10);
							int hz = BitConverter.ToInt32(fmt, 12);
							int bits = BitConverter.ToUInt16(fmt, 22);
							if (hz >= 8000 && hz <= 768000 && bits >= 8 && bits <= 64)
							{
								string khz = (hz % 1000 == 0) ? (hz / 1000) + " kHz" : (hz / 1000.0).ToString("0.0") + " kHz";
								bool lowQ = hz <= 16000;
								string role = isCapture ? "Mic" : "Out";
								string mode = role + " " + khz + " / " + bits + "-bit (" + ch + "ch)" + (lowQ ? " · Hands-Free" : "");
								audioCache.Add(Tuple.Create(combined, mode, lowQ));
							}
						}
					}
					catch { }
				}
			}
			catch { }
		}
	}

	private static void MatchAudioMode(Port p)
	{
		if (string.IsNullOrEmpty(p.Name)) return;
		RefreshAudioCacheIfStale();
		string clean = p.Name.ToLowerInvariant();
		string[] tokens = clean.Split(new[] { ' ', '-', '_', '(', ')', '/' }, StringSplitOptions.RemoveEmptyEntries)
			.Where(t => t.Length >= 3 && t != "usb" && t != "audio" && t != "device" && t != "composite" && t != "input").ToArray();
		List<string> modes = new List<string>();
		bool lowQ = false;
		foreach (var entry in audioCache)
		{
			string hay = entry.Item1.ToLowerInvariant();
			bool match = hay.Contains(clean) || clean.Contains(hay);
			if (!match && tokens.Length > 0)
			{
				int hits = tokens.Count(t => hay.Contains(t));
				match = hits >= Math.Min(2, tokens.Length);
			}
			if (match)
			{
				if (!modes.Contains(entry.Item2)) modes.Add(entry.Item2);
				if (entry.Item3) lowQ = true;
			}
		}
		if (modes.Count > 0)
		{
			p.Audio = true;
			p.AudioMode = string.Join(" · ", modes.Take(2));
			p.AudioLowQuality = lowQ;
		}
	}

	[DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
	private static extern int CM_Get_DevNode_PropertyW(uint node, ref PropertyKey key, out uint type, [Out] byte[] data, ref int size, int flags);

	private static void Describe(Port p, uint dev)
	{
		PropertyKey propertyKey = default(PropertyKey);
		propertyKey.Key = new Guid("540b947e-8b40-45bc-a8a2-6a0b894cbda2");
		propertyKey.Number = 4u;
		PropertyKey key = propertyKey;
		int size = 2048;
		byte[] array = new byte[size];
		p.Name = ((CM_Get_DevNode_PropertyW(dev, ref key, out var type, array, ref size, 0) == 0) ? Wide(array, 0).Trim() : "");
		if (p.Name == "")
		{
			p.Name = Title(dev);
		}
		key.Number = 9u;
		size = array.Length;
		if (CM_Get_DevNode_PropertyW(dev, ref key, out type, array, ref size, 0) == 0 && size >= 16 && type == 4099)
		{
			int num = (array[8] >> 3) & 7;
			p.Panel = (((array[8] & 1) == 0) ? "Internal" : (new string[8] { "Top Panel", "Bottom Panel", "Left Panel", "Right Panel", "Front Panel", "Rear I/O", "", "" })[num]);
		}
		foreach (uint item in Functions(dev, 0))
		{
			string text = Text(item, 5).ToLowerInvariant();
			if (Text(item, 3).IndexOf("HID_DEVICE_SYSTEM_MOUSE", StringComparison.OrdinalIgnoreCase) >= 0 || text == "mouhid")
			{
				p.Mouse = true;
			}
			if (text == "kbdhid")
			{
				p.Keyboard = true;
			}
			if (text == "usbaudio" || text == "usbaudio2")
			{
				p.Audio = true;
			}
			string text2 = Title(item);
			if (text2 != "" && text2.IndexOf("HID", StringComparison.OrdinalIgnoreCase) < 0 && p.Name == "USB Composite Device")
			{
				p.Name = text2;
			}
		}
		if (p.Audio || p.Iso || (!string.IsNullOrEmpty(p.Name) && (p.Name.IndexOf("audio", StringComparison.OrdinalIgnoreCase) >= 0 || p.Name.IndexOf("headset", StringComparison.OrdinalIgnoreCase) >= 0 || p.Name.IndexOf("mic", StringComparison.OrdinalIgnoreCase) >= 0 || p.Name.IndexOf("dac", StringComparison.OrdinalIgnoreCase) >= 0 || p.Name.IndexOf("speaker", StringComparison.OrdinalIgnoreCase) >= 0)))
		{
			MatchAudioMode(p);
		}
	}

	private void Problem(Controller c, string msg)
	{
		c.Partial = true;
		scan.Notes.Add(c.Key + " · " + msg);
	}

	private void Hub(Controller c, string hub, uint node, List<Port> ports, string prefix, int depth)
	{
		if (depth > 7 || hub.Length == 0)
		{
			Problem(c, "Hub name or depth unavailable at " + prefix);
			return;
		}
		using SafeFileHandle safeFileHandle = Open(hub);
		if (safeFileHandle.IsInvalid)
		{
			Problem(c, "Cannot open hub at " + prefix + " (Windows " + Marshal.GetLastWin32Error() + ")");
			return;
		}
		byte[] array = Query(safeFileHandle, 258, 0, 7);
		if (array == null || array[6] == 0)
		{
			Problem(c, "No port information at " + prefix);
			return;
		}
		List<uint> source = ((node == 0) ? new List<uint>() : Children(node).ToList());
		int i;
		for (i = 1; i <= array[6]; i++)
		{
			Port port = new Port();
			port.Number = i;
			port.Depth = depth;
			port.Path = prefix + "." + i;
			Port port2 = port;
			ports.Add(port2);
			byte[] array2 = Query(safeFileHandle, 279, i, 16);
			byte[] array3 = Query(safeFileHandle, 274, i, 35);
			if (array3 == null)
			{
				Problem(c, "Port unreadable at " + port2.Path);
				continue;
			}
			port2.Status = BitConverter.ToInt32(array3, 31);
			byte[] array4 = Query(safeFileHandle, 278, i, 16);
			if (array4 != null)
			{
				port2.External = (array4[8] & 1) != 0;
				port2.Companion = BitConverter.ToUInt16(array4, 14);
				port2.PairHub = Wide(array4, 16);
			}
			port2.Fast = array2 != null && (array2[8] & 4) != 0;
			if (port2.Status == 0)
			{
				continue;
			}
			if (port2.Status != 1)
			{
				port2.Name = "Connection status " + port2.Status;
				continue;
			}
			port2.BcdUsb = BitConverter.ToUInt16(array3, 6);
			port2.Id = $"{BitConverter.ToUInt16(array3, 12):X4}:{BitConverter.ToUInt16(array3, 14):X4}";
			int num = array3[23];
			if (array2 != null && (array2[12] & 5u) != 0)
			{
				num = (((array2[12] & 4u) != 0) ? 4 : 3);
			}
			port2.Hub = array3[24] != 0;
			port2.Fast |= num >= 3;
			port2.Ma = MaxPower(safeFileHandle, i, num >= 3, out bool? sp);
			port2.SelfPowered = sp;
			port2.Speed = ((num < 4) ? (new string[4] { "Low", "Full", "High", "SuperSpeed" })[num] : "SuperSpeed+");
			int num2 = BitConverter.ToInt32(array3, 27);
			for (int j = 0; j < num2 && 35 + j * 11 + 7 <= array3.Length; j++)
			{
				int num3 = 35 + j * 11;
				int num4 = array3[num3 + 3] & 3;
				int num5 = array3[num3 + 6];
				port2.Iso |= num4 == 1;
				if (num4 == 3 && (array3[num3 + 2] & 0x80u) != 0 && num5 > 0)
				{
					int epHz = (num < 2) ? (1000 / num5) : ((num5 <= 16) ? (8000 >> num5 - 1) : 0);
					if (epHz > port2.Hz)
					{
						port2.Hz = epHz;
						port2.BInterval = num5;
					}
				}
			}
			uint num6 = source.FirstOrDefault((uint x) => Num(x, 29) == i);
			if (num6 == 0)
			{
				string key = Wide(Query(safeFileHandle, 264, i, 10), 8);
				if (key != "")
				{
					num6 = source.FirstOrDefault((uint x) => string.Equals(Text(x, 10), key, StringComparison.OrdinalIgnoreCase));
				}
			}
			if (num6 != 0)
			{
				Describe(port2, num6);
			}
			if (port2.Name == "")
			{
				port2.Name = (port2.Hub ? "USB hub" : "USB device");
			}
			if (port2.Hub)
			{
				Hub(c, Wide(Query(safeFileHandle, 261, i, 10), 8), num6, port2.Children, port2.Path, depth + 1);
			}
		}
	}

	public Scan Run()
	{
		scan.Suspend = SuspendStatus();
		Guid g = new Guid("3abf6f2d-71c4-462a-8a92-1e6861e6af27");
		int num = CM_Get_Device_Interface_List_SizeW(out var n, ref g, null, 0);
		if (num != 0 || n < 1)
		{
			throw new Exception("Cannot enumerate USB host controllers (" + num + ").");
		}
		char[] array = new char[n];
		num = CM_Get_Device_Interface_ListW(ref g, null, array, n, 0);
		if (num != 0)
		{
			throw new Exception("Device list changed. Rescan (" + num + ").");
		}
		string text = new string(array);
		char[] separator = new char[1];
		foreach (string item in from x in text.Split(separator, StringSplitOptions.RemoveEmptyEntries)
			orderby x
			select x)
		{
			Controller controller = new Controller();
			controller.Key = "C" + (scan.Controllers.Count + 1);
			controller.Name = "USB host controller";
			Controller controller2 = controller;
			scan.Controllers.Add(controller2);
			string id = Normalize(item).Split(new string[1] { "#{" }, StringSplitOptions.None)[0].Replace('#', '\\');
			uint node = 0u;
			if (CM_Locate_DevNodeW(out var node2, id, 0) == 0)
			{
				controller2.Name = Title(node2);
				Classify(controller2, node2);
				node = Children(node2).FirstOrDefault((uint x) => Id(x).StartsWith("USB\\ROOT_HUB"));
			}
			using (SafeFileHandle safeFileHandle = Open(item))
			{
				if (safeFileHandle.IsInvalid)
				{
					Problem(controller2, "Cannot open controller (Windows " + Marshal.GetLastWin32Error() + ")");
					continue;
				}
				controller2.Root = Wide(Query(safeFileHandle, 258, 0, 6), 4);
			}
			Hub(controller2, controller2.Root, node, controller2.Ports, controller2.Key, 0);
		}
		if (scan.Controllers.Count == 0)
		{
			scan.Notes.Add("Windows returned no USB host controllers.");
		}
		scan.Finish();
		return scan;
	}
}
