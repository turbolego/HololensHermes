using System;
using System.IO;

namespace HololensHermes.HologramPackageTool
{
    internal static class Program
    {
        private static int Main(string[] args)
        {
            if (args.Length != 2 || args[0] != "cube")
            {
                Console.Error.WriteLine("Usage: HologramPackageTool cube <new-output.zip>");
                return 2;
            }

            try
            {
                var package = CubePackageGenerator.Create();
                using (var output = new FileStream(args[1], FileMode.CreateNew, FileAccess.Write))
                    output.Write(package, 0, package.Length);
                Console.WriteLine("Created validated cube package: " + Path.GetFullPath(args[1]));
                return 0;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException ||
                ex is ArgumentException || ex is NotSupportedException)
            {
                Console.Error.WriteLine("Could not create cube package: " + ex.Message);
                return 1;
            }
        }
    }
}
