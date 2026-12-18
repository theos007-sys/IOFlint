internal class Socket
{
	public Controller C;

	public Port A;

	public Port B;

	public string Path => A.Path + ((B == null) ? "" : (" / " + B.Number));

	public bool Fast
	{
		get
		{
			if (!A.Fast)
			{
				if (B != null)
				{
					return B.Fast;
				}
				return false;
			}
			return true;
		}
	}

	public bool Free
	{
		get
		{
			if (A.Status == 0)
			{
				if (B != null)
				{
					return B.Status == 0;
				}
				return true;
			}
			return false;
		}
	}

	public bool Internal
	{
		get
		{
			if (A.External == false)
			{
				if (B != null)
				{
					return B.External == false;
				}
				return true;
			}
			return false;
		}
	}

	public bool Uncertain
	{
		get
		{
			if (A.External.HasValue || (B != null && B.External == true))
			{
				if (B == null)
				{
					return A.Companion > 0;
				}
				return false;
			}
			return true;
		}
	}

	public bool Eligible
	{
		get
		{
			if (Free && !Internal && !C.Partial)
			{
				return !Uncertain;
			}
			return false;
		}
	}

	public int Score => C.Score(Fast);

	public string State
	{
		get
		{
			if (Free)
			{
				if (!Internal)
				{
					if (!Uncertain)
					{
						if (!C.Partial)
						{
							return "Open";
						}
						return "Incomplete scan";
					}
					return "Check connector";
				}
				return "Internal";
			}
			if (A.Status != 1 && (B == null || B.Status != 1))
			{
				return "Unavailable";
			}
			return "Occupied";
		}
	}
}
