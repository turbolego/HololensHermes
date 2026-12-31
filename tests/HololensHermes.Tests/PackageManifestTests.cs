using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Xunit;

namespace HololensHermes.Tests
{
    public class PackageManifestTests
    {
        private static XDocument LoadManifest()
        {
            var directory = new DirectoryInfo(AppContext.BaseDirectory);
            while (directory != null && !File.Exists(Path.Combine(directory.FullName, "Package.appxmanifest")))
                directory = directory.Parent;

            Assert.True(directory != null, "Package.appxmanifest not found above " + AppContext.BaseDirectory);
            return XDocument.Load(Path.Combine(directory.FullName, "Package.appxmanifest"));
        }

        [Fact]
        public void Manifest_DeclaresSpatialPerceptionCapability()
        {
            var doc = LoadManifest();
            var uap2 = XNamespace.Get("http://schemas.microsoft.com/appx/manifest/uap/windows10/2");

            Assert.Contains(doc.Descendants(uap2 + "Capability"),
                capability => (string)capability.Attribute("Name") == "spatialPerception");

            var ignorable = doc.Root.Attribute("IgnorableNamespaces")?.Value ?? string.Empty;
            Assert.Contains("uap2", ignorable);
        }
    }
}