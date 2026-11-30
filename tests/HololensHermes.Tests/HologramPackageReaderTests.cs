using System;
using System.IO;
using System.IO.Compression;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using HololensHermes.Services;
using Xunit;

namespace HololensHermes.Tests
{
    public sealed class HologramPackageReaderTests
    {
        [Fact]
        public void Read_ValidZip_ReturnsCenteredTriangleAndManifest()
        {
            var glb = CreateTriangleGlb();

            var package = HologramPackageReader.Read(CreatePackage(glb, "model-1", "Blue cube",
                "front", 1f, Sha256(glb)));

            Assert.Equal("model-1", package.AssetId);
            Assert.Equal("Blue cube", package.Name);
            Assert.Equal("front", package.Placement);
            Assert.Equal(1f, package.RecommendedScale);
            Assert.Equal(3, package.Positions.Length);
            Assert.Equal(3, package.Indices.Length);
            Assert.Equal(3, package.Normals.Length);
            Assert.Equal(3, package.Colors.Length);
            Assert.Equal(new Vector3(1f, 1f, 0f), package.BoundsMeters);
            Assert.Equal(new Vector3(-0.5f, -0.5f, 0f), package.Positions[0]);
        }

        [Fact]
        public void Read_ChecksumMismatch_RejectsPackage()
        {
            var glb = CreateTriangleGlb();

            var error = Assert.Throws<InvalidDataException>(() =>
                HologramPackageReader.Read(CreatePackage(glb, "model-1", "Blue cube", "front", 1f,
                    new string('0', 64))));

            Assert.Contains("checksum", error.Message);
        }

        [Fact]
        public void Read_PathTraversalEntry_RejectsArchive()
        {
            var glb = CreateTriangleGlb();
            var package = CreatePackage(glb, "model-1", "Blue cube", "front", 1f, Sha256(glb),
                "../outside.txt");

            Assert.Throws<InvalidDataException>(() => HologramPackageReader.Read(package));
        }

        [Fact]
        public void Read_OversizedArchive_RejectsBeforeParsing()
        {
            var bytes = new byte[HologramPackageReader.MaxPackageBytes + 1];

            Assert.Throws<InvalidDataException>(() => HologramPackageReader.Read(bytes));
        }

        [Fact]
        public void Read_CompressedMeshExtension_RejectsUnsupportedGeometry()
        {
            var glb = CreateTriangleGlb(
                "{\"asset\":{\"version\":\"2.0\"},\"extensionsUsed\":[\"KHR_draco_mesh_compression\"]," +
                "\"buffers\":[{\"byteLength\":36}],\"bufferViews\":[{\"buffer\":0,\"byteLength\":36}]," +
                "\"accessors\":[{\"bufferView\":0,\"componentType\":5126,\"count\":3,\"type\":\"VEC3\"}]," +
                "\"meshes\":[{\"primitives\":[{\"attributes\":{\"POSITION\":0}}]}]}");
            var package = CreatePackage(glb, "model-1", "Blue cube", "front", 1f, Sha256(glb));

            var error = Assert.Throws<InvalidDataException>(() => HologramPackageReader.Read(package));

            Assert.Contains("compressed", error.Message);
        }

        [Fact]
        public void Read_ModelIndexOutsidePrimitive_RejectsPackage()
        {
            var glb = CreateTriangleGlb(
                "{\"asset\":{\"version\":\"2.0\"},\"buffers\":[{\"byteLength\":36}]," +
                "\"bufferViews\":[{\"buffer\":0,\"byteLength\":36}]," +
                "\"accessors\":[{\"bufferView\":0,\"componentType\":5126,\"count\":3,\"type\":\"VEC3\"}]," +
                "\"meshes\":[{\"primitives\":[{\"attributes\":{\"POSITION\":0},\"indices\":1}]}]}");
            var package = CreatePackage(glb, "model-1", "Blue cube", "front", 1f, Sha256(glb));

            Assert.Throws<InvalidDataException>(() => HologramPackageReader.Read(package));
        }

        [Fact]
        public void Read_InvalidScale_RejectsManifest()
        {
            var glb = CreateTriangleGlb();
            var package = CreatePackage(glb, "model-1", "Blue cube", "front", 11f, Sha256(glb));

            Assert.Throws<InvalidDataException>(() => HologramPackageReader.Read(package));
        }

        [Fact]
        public void Read_DuplicateManifestProperty_RejectsPackage()
        {
            var glb = CreateTriangleGlb();
            var manifest = "{\"schemaVersion\":1,\"schemaVersion\":1,\"assetId\":\"model-1\"," +
                "\"name\":\"Blue cube\",\"format\":\"glb\",\"units\":\"meters\",\"sha256\":\"" +
                Sha256(glb) + "\"}";
            var package = CreatePackage(glb, "model-1", "Blue cube", "front", 1f, Sha256(glb),
                null, manifest);

            Assert.Throws<InvalidDataException>(() => HologramPackageReader.Read(package));
        }

        private static byte[] CreatePackage(byte[] glb, string assetId, string name, string placement,
            float scale, string sha256, string extraEntry = null, string manifestOverride = null)
        {
            var manifest = manifestOverride ?? string.Format(
                "{{\"schemaVersion\":1,\"assetId\":\"{0}\",\"name\":\"{1}\",\"format\":\"glb\"," +
                "\"units\":\"meters\",\"recommendedScale\":{2},\"placement\":\"{3}\",\"sha256\":\"{4}\"}}",
                assetId, name, scale.ToString(System.Globalization.CultureInfo.InvariantCulture), placement, sha256);
            using (var output = new MemoryStream())
            {
                using (var archive = new ZipArchive(output, ZipArchiveMode.Create, true))
                {
                    WriteEntry(archive, "manifest.json", Encoding.UTF8.GetBytes(manifest));
                    WriteEntry(archive, "model.glb", glb);
                    if (extraEntry != null) WriteEntry(archive, extraEntry, new byte[] { 1 });
                }
                return output.ToArray();
            }
        }

        private static void WriteEntry(ZipArchive archive, string name, byte[] bytes)
        {
            var entry = archive.CreateEntry(name);
            using (var stream = entry.Open()) stream.Write(bytes, 0, bytes.Length);
        }

        private static byte[] CreateTriangleGlb(string json = null)
        {
            json = json ?? "{\"asset\":{\"version\":\"2.0\"},\"buffers\":[{\"byteLength\":36}]," +
                "\"bufferViews\":[{\"buffer\":0,\"byteOffset\":0,\"byteLength\":36}]," +
                "\"accessors\":[{\"bufferView\":0,\"componentType\":5126,\"count\":3,\"type\":\"VEC3\"}]," +
                "\"meshes\":[{\"primitives\":[{\"attributes\":{\"POSITION\":0}}]}]}";
            var jsonBytes = Encoding.UTF8.GetBytes(json);
            int paddedJsonLength = (jsonBytes.Length + 3) & ~3;
            int binaryLength = 36;
            var result = new byte[12 + 8 + paddedJsonLength + 8 + binaryLength];
            WriteUInt32(result, 0, 0x46546C67);
            WriteUInt32(result, 4, 2);
            WriteUInt32(result, 8, (uint)result.Length);
            WriteUInt32(result, 12, (uint)paddedJsonLength);
            WriteUInt32(result, 16, 0x4E4F534A);
            Buffer.BlockCopy(jsonBytes, 0, result, 20, jsonBytes.Length);
            for (int i = jsonBytes.Length; i < paddedJsonLength; i++) result[20 + i] = 0x20;
            int binHeader = 20 + paddedJsonLength;
            WriteUInt32(result, binHeader, (uint)binaryLength);
            WriteUInt32(result, binHeader + 4, 0x004E4942);
            WriteFloat(result, binHeader + 8, 0f);
            WriteFloat(result, binHeader + 12, 0f);
            WriteFloat(result, binHeader + 16, 0f);
            WriteFloat(result, binHeader + 20, 1f);
            WriteFloat(result, binHeader + 24, 0f);
            WriteFloat(result, binHeader + 28, 0f);
            WriteFloat(result, binHeader + 32, 0f);
            WriteFloat(result, binHeader + 36, 1f);
            WriteFloat(result, binHeader + 40, 0f);
            return result;
        }

        private static void WriteUInt32(byte[] bytes, int offset, uint value)
        {
            bytes[offset] = (byte)value;
            bytes[offset + 1] = (byte)(value >> 8);
            bytes[offset + 2] = (byte)(value >> 16);
            bytes[offset + 3] = (byte)(value >> 24);
        }

        private static void WriteFloat(byte[] bytes, int offset, float value)
        {
            Buffer.BlockCopy(BitConverter.GetBytes(value), 0, bytes, offset, 4);
        }

        private static string Sha256(byte[] bytes)
        {
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", string.Empty);
        }
    }
}
