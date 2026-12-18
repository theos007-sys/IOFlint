using System;
using System.Collections.Generic;
using System.Linq;

internal class Scan
{
	public List<Controller> Controllers = new List<Controller>();

	public List<Socket> Sockets = new List<Socket>();

	public List<string> Notes = new List<string>();

	public DateTime Time = DateTime.Now;

	public string Suspend = "Unknown";

	public IEnumerable<Socket> Ranked => from s in Sockets
		where s.Eligible
		orderby s.Score descending, s.A.Number
		select s;

	public void Finish()
	{
		Sockets.Clear();
		foreach (Controller controller in Controllers)
		{
			controller.Compute();
			foreach (Port port2 in controller.Ports)
			{
				port2.Paired = false;
			}
			foreach (Port a in controller.Ports.OrderByDescending((Port p) => p.Companion > 0))
			{
				if (a.Paired)
				{
					continue;
				}
				Port port = null;
				if (a.Companion > 0 && a.Companion != a.Number && string.Equals(Reader.Normalize(a.PairHub), Reader.Normalize(controller.Root), StringComparison.OrdinalIgnoreCase))
				{
					port = controller.Ports.FirstOrDefault((Port p) => p.Number == a.Companion && !p.Paired);
				}
				if (port != null)
				{
					port.Paired = true;
				}
				a.Paired = true;
				Sockets.Add(new Socket
				{
					C = controller,
					A = a,
					B = port
				});
			}
		}
	}
}
