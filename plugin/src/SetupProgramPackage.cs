using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;

namespace EMMA3.Client
{
    internal sealed class SetupProgramPackage
    {
        private static readonly Dictionary<string, string> Files = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "CarrierPilot", "EMM-A Carrier Pilot.txt" },
            { "CarrierLcd", "EMM-A Carrier LCD.txt" },
            { "CarrierCommander", "EMM-A Carrier.txt" },
            { "CarrierFleet", "EMM-A Carrier Fleet.txt" },
            { "MinerPilot", "EMM-A Miner Pilot.txt" },
            { "MinerCommander", "EMM-A Miner.txt" }
        };
        private readonly Dictionary<string, string> programs = new Dictionary<string, string>(StringComparer.Ordinal);
        public string Fingerprint { get; private set; }
        public string this[string role] { get { return programs[role]; } }

        [DataContract]
        private sealed class Entry
        {
            [DataMember(Name = "version")] public string Version { get; set; }
            [DataMember(Name = "role")] public string Role { get; set; }
            [DataMember(Name = "file")] public string File { get; set; }
            [DataMember(Name = "characters")] public int Characters { get; set; }
            [DataMember(Name = "sha256")] public string Hash { get; set; }
        }

        public static SetupProgramPackage Read(string folder)
        {
            byte[] manifest = ReadBounded(Path.Combine(folder, "module-build.json"), 8192);
            Entry[] entries;
            using (var stream = new MemoryStream(manifest))
                entries = new DataContractJsonSerializer(typeof(Entry[])).ReadObject(stream) as Entry[];
            if (entries == null || entries.Length != Files.Count) throw new InvalidDataException("Expected six setup roles.");

            var result = new SetupProgramPackage { Fingerprint = Digest(manifest) };
            foreach (var entry in entries)
            {
                string path;
                if (entry == null || entry.Version != "0.10.30B" || string.IsNullOrEmpty(entry.Role) || !Files.TryGetValue(entry.Role, out path)
                    || entry.File != path || result.programs.ContainsKey(entry.Role))
                    throw new InvalidDataException("Setup role or file does not match the fixed package layout.");
                byte[] bytes = ReadBounded(Path.Combine(folder, path), 400000);
                string text = new UTF8Encoding(false, true).GetString(bytes);
                if (!string.Equals(Digest(bytes), entry.Hash, StringComparison.OrdinalIgnoreCase)
                    || text.Length != entry.Characters || text.Length == 0 || text.Length >= 100000)
                    throw new InvalidDataException("Setup program does not match its packaged hash and size.");
                result.programs.Add(entry.Role, text);
            }
            return result;
        }

        internal static string ReadStation(string folder)
        {
            byte[] bytes = ReadBounded(Path.Combine(folder, "EMM-A Station Ledger.txt"), 400000);
            string hash = Encoding.ASCII.GetString(ReadBounded(Path.Combine(folder, "sha256.txt"), 64));
            string program = new UTF8Encoding(false, true).GetString(bytes);
            if (!string.Equals(hash, Digest(bytes), StringComparison.OrdinalIgnoreCase) || program.Length >= 100000)
                throw new InvalidDataException("Invalid Station Ledger package.");
            return program;
        }

        private static byte[] ReadBounded(string path, int maximum)
        {
            using (var file = File.OpenRead(path))
            {
                if (file.Length <= 0 || file.Length > maximum) throw new InvalidDataException("Setup file has an invalid size.");
                var data = new byte[(int)file.Length];
                int position = 0, count;
                while (position < data.Length && (count = file.Read(data, position, data.Length - position)) != 0)
                    position += count;
                if (position != data.Length || file.ReadByte() != -1) throw new InvalidDataException("Setup file changed during read.");
                return data;
            }
        }

        private static string Digest(byte[] bytes)
        {
            using (var hash = SHA256.Create()) return BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-", "");
        }
    }
}
