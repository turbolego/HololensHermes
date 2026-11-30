using System;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using HololensHermes.Services;

namespace HololensHermes.HologramPackageTool
{
    public static class CubePackageGenerator
    {
        private const string ModelJson =
            "{\"asset\":{\"version\":\"2.0\"},\"scene\":0,\"scenes\":[{\"nodes\":[0]}]," +
            "\"nodes\":[{\"mesh\":0}],\"buffers\":[{\"byteLength\":360}]," +
            "\"bufferViews\":[{\"buffer\":0,\"byteOffset\":0,\"byteLength\":288,\"target\":34962}," +
            "{\"buffer\":0,\"byteOffset\":288,\"byteLength\":72,\"target\":34963}]," +
            "\"accessors\":[{\"bufferView\":0,\"componentType\":5126,\"count\":24,\"type\":\"VEC3\"," +
            "\"min\":[-0.5,-0.5,-0.5],\"max\":[0.5,0.5,0.5]}," +
            "{\"bufferView\":1,\"componentType\":5123,\"count\":36,\"type\":\"SCALAR\"}]," +
            "\"meshes\":[{\"primitives\":[{\"attributes\":{\"POSITION\":0},\"indices\":1}]}]}";

        public static byte[] Create()
        {
            var model = CreateGlb();
            string hash;
            using (var sha = SHA256.Create())
                hash = BitConverter.ToString(sha.ComputeHash(model)).Replace("-", "").ToLowerInvariant();
            var manifest = "{\"schemaVersion\":1,\"assetId\":\"procedural-cube-1m\"," +
                "\"name\":\"Procedural cube\",\"format\":\"glb\",\"units\":\"meters\"," +
                "\"recommendedScale\":1,\"placement\":\"front\",\"sha256\":\"" + hash + "\"}";

            byte[] package;
            using (var output = new MemoryStream())
            {
                using (var archive = new ZipArchive(output, ZipArchiveMode.Create, true))
                {
                    WriteEntry(archive, "manifest.json", Encoding.UTF8.GetBytes(manifest));
                    WriteEntry(archive, "model.glb", model);
                }
                package = output.ToArray();
            }

            HologramPackageReader.Read(package);
            return package;
        }

        private static byte[] CreateGlb()
        {
            float[] positions =
            {
                -0.5f,-0.5f, 0.5f,  0.5f,-0.5f, 0.5f,  0.5f, 0.5f, 0.5f, -0.5f, 0.5f, 0.5f,
                 0.5f,-0.5f,-0.5f, -0.5f,-0.5f,-0.5f, -0.5f, 0.5f,-0.5f,  0.5f, 0.5f,-0.5f,
                -0.5f,-0.5f,-0.5f, -0.5f,-0.5f, 0.5f, -0.5f, 0.5f, 0.5f, -0.5f, 0.5f,-0.5f,
                 0.5f,-0.5f, 0.5f,  0.5f,-0.5f,-0.5f,  0.5f, 0.5f,-0.5f,  0.5f, 0.5f, 0.5f,
                -0.5f, 0.5f, 0.5f,  0.5f, 0.5f, 0.5f,  0.5f, 0.5f,-0.5f, -0.5f, 0.5f,-0.5f,
                -0.5f,-0.5f,-0.5f,  0.5f,-0.5f,-0.5f,  0.5f,-0.5f, 0.5f, -0.5f,-0.5f, 0.5f
            };
            var json = Encoding.UTF8.GetBytes(ModelJson);
            int jsonLength = (json.Length + 3) & ~3;
            using (var output = new MemoryStream())
            using (var writer = new BinaryWriter(output))
            {
                writer.Write(0x46546C67u);
                writer.Write(2u);
                writer.Write((uint)(12 + 8 + jsonLength + 8 + 360));
                writer.Write((uint)jsonLength);
                writer.Write(0x4E4F534Au);
                writer.Write(json);
                for (int i = json.Length; i < jsonLength; i++) writer.Write((byte)0x20);
                writer.Write(360u);
                writer.Write(0x004E4942u);
                foreach (float position in positions) writer.Write(position);
                for (ushort face = 0; face < 6; face++)
                {
                    ushort first = (ushort)(face * 4);
                    writer.Write(first);
                    writer.Write((ushort)(first + 1));
                    writer.Write((ushort)(first + 2));
                    writer.Write(first);
                    writer.Write((ushort)(first + 2));
                    writer.Write((ushort)(first + 3));
                }
                return output.ToArray();
            }
        }

        private static void WriteEntry(ZipArchive archive, string name, byte[] bytes)
        {
            var entry = archive.CreateEntry(name, CompressionLevel.NoCompression);
            entry.LastWriteTime = new DateTimeOffset(1980, 1, 1, 0, 0, 0, TimeSpan.Zero);
            using (var stream = entry.Open()) stream.Write(bytes, 0, bytes.Length);
        }
    }
}
