using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.Web.WebView2.Core;

namespace DacEqSwitcher
{
    /// Files inside the program.
    static class Resources
    {
        /// For what can be made again at any time.
        public static string LocalFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DAC EQ Switcher 3");

        public static Stream Open(string name) => Assembly.GetExecutingAssembly().GetManifestResourceStream(name);

        /// WebView2 comes as two libraries. Both are inside the program so that it stays a single file; Windows can load
        /// one of them only from a real file.
        public static void PrepareWebView()
        {
            const string Library = "Microsoft.Web.WebView2.Core", Loader = "WebView2Loader.dll";
            AppDomain.CurrentDomain.AssemblyResolve += (s, e) => new AssemblyName(e.Name).Name == Library ? Assembly.Load(Read(Library + ".dll")) : null;
            Directory.CreateDirectory(LocalFolder);
            string file = Path.Combine(LocalFolder, Loader);
            byte[] wanted = Read(Loader);
            if (!File.Exists(file) || !File.ReadAllBytes(file).SequenceEqual(wanted)) File.WriteAllBytes(file, wanted);
            UseLoader();
        }

        /// On its own because it needs the library that is only found from here on.
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static void UseLoader() => CoreWebView2Environment.SetLoaderDllFolderPath(LocalFolder);

        static byte[] Read(string name)
        {
            using (var from = Open(name))
            using (var to = new MemoryStream())
            {
                from.CopyTo(to);
                return to.ToArray();
            }
        }
    }
}
