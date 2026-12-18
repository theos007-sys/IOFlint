using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

internal class Report
{
	public static string ForDevice(Scan s, Controller c, Port p)
	{
		string text = p.Name + "  ·  " + p.Path + "  ·  " + p.Depth + " hub hops. ";
		if (c.Partial)
		{
			return text + "Scan incomplete. Rescan to verify.";
		}
		Socket socket = s.Ranked.FirstOrDefault();
		if (p.Depth > 0)
		{
			return text + ((socket == null) ? "Try a direct motherboard port." : ("Try " + socket.Path + " to bypass the hub."));
		}
		Socket socket2 = s.Ranked.FirstOrDefault((Socket x) => x.C != c && x.C.Base > 40);
		if (socket2 != null && socket2.Score > c.Score(p.Fast))
		{
			return text + "Compare with " + socket2.Path + " on " + socket2.C.Key + ".";
		}
		return text + ((s.Controllers.Count == 1) ? "All detected ports share this controller. No move needed." : "Direct root connection. No clear benefit from moving.");
	}

	public static string Advice(Scan s)
	{
		Socket socket = s.Ranked.FirstOrDefault();
		if (socket == null)
		{
			return "No confirmed open root port. Check the port list and scan notes.";
		}
		var list = s.Controllers.SelectMany((Controller c) => from p in c.Devices
			where p.Mouse
			select new
			{
				C = c,
				P = p
			}).ToList();
		if (list.Count == 0)
		{
			return "No mouse HID identified. Best open candidate: " + socket.Path + ".";
		}
		List<string> list2 = new List<string>();
		foreach (var item in list)
		{
			list2.Add(ForDevice(s, item.C, item.P));
		}
		return string.Join(Environment.NewLine, list2);
	}

	public static string Build(Scan s)
	{
		StringBuilder stringBuilder = new StringBuilder();
		stringBuilder.AppendLine("IOFLINT   |   " + s.Time.ToString("yyyy-MM-dd hh:mm:ss tt"));
		stringBuilder.AppendLine("USB selective suspend (AC): " + s.Suspend);
		stringBuilder.AppendLine(Advice(s));
		stringBuilder.AppendLine();
		foreach (Controller controller in s.Controllers)
		{
			stringBuilder.AppendLine(controller.Key + "  " + controller.Name + "  |  " + controller.Route + "  |  " + controller.Basis);
			stringBuilder.AppendLine(string.Format("    {0} devices, {1} isochronous, {2} high-rate devices, {3} load{4}", controller.Count, controller.Iso, controller.High, controller.Label, controller.Partial ? " (incomplete)" : ""));
			foreach (Port item in controller.All.Where((Port x) => x.Status != 0))
			{
				stringBuilder.AppendLine("    " + item.Path + "  " + item.Info + "  |  " + item.Depth + " hub hops");
			}
		}
		stringBuilder.AppendLine("\nOPEN ROOT PORTS   |   highest score first");
		foreach (Socket item2 in s.Ranked)
		{
			stringBuilder.AppendLine(string.Format("{0,4}  {1,-15} {2}  {3}", item2.Score, item2.Path, item2.C.Route, item2.Fast ? "USB 3.x" : "USB 2 / unconfirmed speed"));
		}
		if (!s.Ranked.Any())
		{
			stringBuilder.AppendLine("None confirmed.");
		}
		stringBuilder.AppendLine("\nPHYSICAL PORT GROUPS");
		foreach (Socket item3 in from x in s.Sockets
			orderby x.C.Key, x.A.Number
			select x)
		{
			stringBuilder.AppendLine(item3.Path + "  " + item3.State + (item3.Fast ? "  USB 3.x" : ""));
		}
		foreach (string item4 in s.Notes.Distinct())
		{
			stringBuilder.AppendLine("Note: " + item4);
		}
		stringBuilder.AppendLine("\nC1.3.2 = controller 1, root port 3, hub port 2. A slash joins companion port numbers.");
		stringBuilder.AppendLine("Routes are estimates. Scores are points, not milliseconds. IN rates use endpoint intervals.");
		return stringBuilder.ToString();
	}
}
