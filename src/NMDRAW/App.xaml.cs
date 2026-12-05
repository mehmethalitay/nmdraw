using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;

namespace NMDRAW
{
    public partial class App : Application
    {
        public static List<string> StartupDxfPaths { get; } = new List<string>();

        protected override void OnStartup(StartupEventArgs e)
        {
            StartupDxfPaths.Clear();
            if (e?.Args != null)
            {
                foreach (string arg in e.Args)
                {
                    if (!string.IsNullOrWhiteSpace(arg) &&
                        arg.EndsWith(".dxf", StringComparison.OrdinalIgnoreCase) &&
                        File.Exists(arg))
                    {
                        StartupDxfPaths.Add(Path.GetFullPath(arg));
                    }
                }
            }

            base.OnStartup(e);
        }
    }
}
