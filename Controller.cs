using System.Collections.Generic;
using System.Linq;

internal class Controller
{
	public string PciId = "";

	public string Key;

	public string Name;

	public string Location = "";

	public string Route = "Unknown Routing";

	public string Basis = "No verified path";

	public string Root = "";

	public int Base = 40;

	public bool Partial;

	public List<Port> Ports = new List<Port>();

	public int Count;

	public int Iso;

	public int High;

	public int Load;

	public IEnumerable<Port> All => Ports.SelectMany((Port p) => p.Tree());

	public IEnumerable<Port> Devices => All.Where((Port p) => p.Status == 1 && !p.Hub);

	public string Label
	{
		get
		{
			if (Load != 0)
			{
				if (Load >= 4)
				{
					if (Load >= 7)
					{
						return "Heavy";
					}
					return "Moderate";
				}
				return "Low";
			}
			return "Idle";
		}
	}

	public void Compute()
	{
		List<Port> list = Devices.ToList();
		Count = list.Count;
		Iso = list.Count((Port p) => p.Iso);
		High = list.Count((Port p) => p.Hz >= 2000);
		Load = Count + 2 * Iso + High;
	}

	public int Score(bool fast)
	{
		return Base - 3 * Count - 8 * Iso + (fast ? 5 : 0);
	}

	public void Classify(string route, int points, string why)
	{
		Route = route;
		Base = points;
		Basis = why;
	}
}
