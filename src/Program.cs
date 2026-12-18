using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

internal static class Program
{
	[DllImport("user32.dll")]
	private static extern bool SetProcessDPIAware();

	[STAThread]
	private static int Main(string[] args)
	{
		SetProcessDPIAware();
		Application.EnableVisualStyles();
		Application.SetCompatibleTextRenderingDefault(defaultValue: false);
		if (args.Length > 0 && args[0] == "--maptest")
		{
			return Live.Test();
		}
		Application.Run(new Live());
		return 0;
	}
}
