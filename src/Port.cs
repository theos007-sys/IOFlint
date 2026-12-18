using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

internal class Port
{
	public int Number;

	public int Companion;

	public int Depth;

	public int Status = -1;

	public int Hz;

	public int BInterval;

	public int BcdUsb;

	public int Ma = -1;

	public bool? SelfPowered;

	public string Panel = "";

	public string Path;

	public string Name = "";

	public string Speed = "";

	public string PairHub = "";

	public string Id = "";

	public bool Hub;

	public bool Mouse;

	public bool Keyboard;

	public bool Iso;

	public bool Audio;

	public string AudioMode = "";

	public bool AudioLowQuality;

	public bool Fast;

	public bool Paired;

	public bool? External;

	public List<Port> Children = new List<Port>();

	public bool LikelyMouse
	{
		get
		{
			if (Mouse)
			{
				if (Keyboard)
				{
					return Regex.IsMatch(Name, "mouse|deathadder|viper|basilisk|superlight|receiver|dongle", RegexOptions.IgnoreCase);
				}
				return true;
			}
			return false;
		}
	}

	public bool IsWirelessDongle => !Hub && !string.IsNullOrEmpty(Name) && Regex.IsMatch(
		Name,
		@"lightspeed|hyperspeed|slipstream|unifying|logi bolt|2\.4\s?g|wireless receiver|nano receiver|dongle|xbox wireless|wireless adapter|wireless controller|wireless mouse|wireless headset|wireless gaming",
		RegexOptions.IgnoreCase);

	public bool IsUsb2Fallback => !Hub && Fast && !string.IsNullOrEmpty(Speed)
		&& Speed.Equals("High", System.StringComparison.OrdinalIgnoreCase)
		&& (BcdUsb >= 0x0300 || (BcdUsb == 0x0210 && !Mouse && !Keyboard));

	public string UsbSpecText
	{
		get
		{
			if (BcdUsb <= 0)
			{
				return "";
			}
			int major = (BcdUsb >> 8) & 0xFF;
			int minor = (BcdUsb >> 4) & 0x0F;
			int sub = BcdUsb & 0x0F;
			if (major == 3 && minor >= 2) return "USB 3.2";
			if (major == 3 && minor == 1) return "USB 3.1";
			if (major == 3) return "USB 3.0";
			if (major == 2 && minor == 1) return "USB 2.1";
			if (major == 2) return "USB 2.0";
			if (major == 1 && minor == 1) return "USB 1.1";
			return sub > 0 ? $"USB {major}.{minor}.{sub}" : $"USB {major}.{minor}";
		}
	}

	public string Info => string.Join(" · ", new string[7]
	{
		Name,
		Id,
		Speed,
		Mouse ? "Mouse HID" : "",
		Keyboard ? "Keyboard HID" : "",
		Iso ? "Isochronous" : "",
		(Hz > 0) ? ("IN ~" + Hz + " Hz") : ""
	}.Where((string x) => x != ""));

	public IEnumerable<Port> Tree()
	{
		yield return this;
		foreach (Port c in Children)
		{
			foreach (Port item in c.Tree())
			{
				yield return item;
			}
		}
	}
}
