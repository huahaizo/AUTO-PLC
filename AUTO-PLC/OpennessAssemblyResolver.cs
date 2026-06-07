using System;
using System.IO;
using System.Reflection;

namespace AUTO_PLC
{
    internal static class OpennessAssemblyResolver
    {
        private static readonly object SyncRoot = new object();
        private static bool registered;
        private static string publicApiDir;

        public static void Configure(AutoPlcSettings settings)
        {
            if (settings == null)
            {
                settings = new AutoPlcSettings();
            }

            settings.EnsureTiaPortalDefaults();
            lock (SyncRoot)
            {
                publicApiDir = settings.TiaPortalPublicApiDir;
                if (!registered)
                {
                    AppDomain.CurrentDomain.AssemblyResolve += ResolveAssembly;
                    registered = true;
                }
            }
        }

        private static Assembly ResolveAssembly(object sender, ResolveEventArgs args)
        {
            var requested = new AssemblyName(args.Name);
            if (!requested.Name.StartsWith("Siemens.Engineering", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            string root;
            lock (SyncRoot)
            {
                root = publicApiDir;
            }

            if (string.IsNullOrWhiteSpace(root))
            {
                return null;
            }

            string assemblyPath = Path.Combine(root, requested.Name + ".dll");
            if (File.Exists(assemblyPath))
            {
                return Assembly.LoadFrom(assemblyPath);
            }

            string net48AssemblyPath = Path.Combine(root, "net48", requested.Name + ".dll");
            if (File.Exists(net48AssemblyPath))
            {
                return Assembly.LoadFrom(net48AssemblyPath);
            }

            return null;
        }
    }
}
