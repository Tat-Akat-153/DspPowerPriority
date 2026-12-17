using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;

namespace DspPowerPriority
{
    /// <summary>Per-planet persistent settings. Entity ids are planet-local in DSP.</summary>
    public sealed class PlanetPriorities
    {
        public readonly ConcurrentDictionary<long, int> Values = new ConcurrentDictionary<long, int>();
        public readonly ConcurrentDictionary<long, int> ProtoDefaults = new ConcurrentDictionary<long, int>();
    }

    /// <summary>
    /// Save-game-linked data. Keys combine facility kind and entity id; planets are
    /// stored separately so entity ids from different planets never collide.
    /// </summary>
    public sealed class PriorityStore
    {
        public const string SidecarExtension = ".dpprio";
        public static Func<string> SaveFolderProvider;
        public static Action<string> LogInfo = delegate { };
        public static Action<string> LogWarning = delegate { };
        public static Action<string> LogError = delegate { };
        private const int Magic = 0x44505052; // DPPR
        private const int FormatVersion = 1;

        private readonly ConcurrentDictionary<int, PlanetPriorities> planets = new ConcurrentDictionary<int, PlanetPriorities>();
        private string loadedSaveName;

        public int DefaultPriority { get; set; } = PriorityData.DefaultPriority;
        public int GeneratorDefault { get; set; } = 0;
        public int ExchangerDefault { get; set; } = -1;
        public bool HasData { get; private set; }

        public int GetDefault(FacilityKind kind)
        {
            return kind == FacilityKind.Exchanger ? ExchangerDefault : GeneratorDefault;
        }

        public bool IsOverridden(int planetId, FacilityKind kind, int entityId)
        {
            PlanetPriorities p = GetPlanet(planetId, false);
            return p != null && p.Values.ContainsKey(PriorityData.MakeKey(kind, entityId));
        }

        public bool HasProtoDefault(int planetId, FacilityKind kind, int protoId)
        {
            PlanetPriorities p = GetPlanet(planetId, false);
            return p != null && p.ProtoDefaults.ContainsKey(MakeProtoKey(kind, protoId));
        }

        public PlanetPriorities GetPlanet(int planetId, bool create)
        {
            PlanetPriorities p;
            if (!planets.TryGetValue(planetId, out p) && create)
                p = planets.GetOrAdd(planetId, _ => new PlanetPriorities());
            return p;
        }

        public int Get(int planetId, FacilityKind kind, int entityId, int protoId)
        {
            PlanetPriorities p = GetPlanet(planetId, false);
            if (p != null)
            {
                int value;
                if (p.Values.TryGetValue(PriorityData.MakeKey(kind, entityId), out value)) return value;
                if (protoId > 0 && p.ProtoDefaults.TryGetValue(MakeProtoKey(kind, protoId), out value)) return value;
            }
            return GetDefault(kind);
        }

        public void Set(int planetId, FacilityKind kind, int entityId, int protoId, int value, bool setProtoDefault)
        {
            PlanetPriorities p = GetPlanet(planetId, true);
            p.Values[PriorityData.MakeKey(kind, entityId)] = value;
            if (setProtoDefault && protoId > 0) p.ProtoDefaults[MakeProtoKey(kind, protoId)] = value;
        }

        public void Reset(int planetId, FacilityKind kind, int entityId, int protoId, bool clearProtoDefault)
        {
            PlanetPriorities p = GetPlanet(planetId, false);
            if (p == null) return;
            int removed;
            p.Values.TryRemove(PriorityData.MakeKey(kind, entityId), out removed);
            if (clearProtoDefault && protoId > 0) p.ProtoDefaults.TryRemove(MakeProtoKey(kind, protoId), out removed);
        }

        public void Remove(int planetId, FacilityKind kind, int entityId)
        {
            PlanetPriorities p = GetPlanet(planetId, false);
            int removed;
            if (p != null) p.Values.TryRemove(PriorityData.MakeKey(kind, entityId), out removed);
        }

        public int PrunePlanet(int planetId, HashSet<long> liveEntityKeys, HashSet<long> liveProtoKeys)
        {
            PlanetPriorities p = GetPlanet(planetId, false);
            if (p == null) return 0;
            int removed = 0;
            var entityKeys = new List<long>(p.Values.Keys);
            foreach (long key in entityKeys)
            {
                int old;
                if (!liveEntityKeys.Contains(key) && p.Values.TryRemove(key, out old)) removed++;
            }
            var protoKeys = new List<long>(p.ProtoDefaults.Keys);
            foreach (long key in protoKeys)
            {
                int old;
                if (!liveProtoKeys.Contains(key) && p.ProtoDefaults.TryRemove(key, out old)) removed++;
            }
            return removed;
        }

        public int SetMatching(IList<FacilityRef> facilities, int planetId, int protoId, FacilityKind? kind,
            int value, bool includeAllKindsForProto, bool updateProtoDefault)
        {
            int changed = 0;
            PlanetPriorities p = GetPlanet(planetId, true);
            for (int i = 0; i < facilities.Count; i++)
            {
                FacilityRef f = facilities[i];
                if (f.PlanetId != planetId || f.ProtoId != protoId) continue;
                if (kind.HasValue && f.Kind != kind.Value && !includeAllKindsForProto) continue;
                p.Values[PriorityData.MakeKey(f.Kind, f.EntityId)] = value;
                changed++;
            }
            if (updateProtoDefault && protoId > 0)
            {
                FacilityKind k = kind ?? FacilityKind.Generator;
                p.ProtoDefaults[MakeProtoKey(k, protoId)] = value;
            }
            return changed;
        }

        public static long MakeProtoKey(FacilityKind kind, int protoId)
        {
            return PriorityData.MakeKey(kind, protoId);
        }

        public PlanetPriorities ClonePlanet(int planetId)
        {
            PlanetPriorities p = GetPlanet(planetId, false);
            if (p == null) return null;
            PlanetPriorities copy = new PlanetPriorities();
            foreach (var kv in p.Values) copy.Values[kv.Key] = kv.Value;
            foreach (var kv in p.ProtoDefaults) copy.ProtoDefaults[kv.Key] = kv.Value;
            return copy;
        }

        public void RestorePlanet(int planetId, PlanetPriorities snapshot)
        {
            PlanetPriorities old;
            if (snapshot == null) planets.TryRemove(planetId, out old);
            else planets[planetId] = snapshot;
        }

        public void Clear()
        {
            planets.Clear();
            loadedSaveName = null;
            HasData = false;
        }

        public void BeginSave(string saveName)
        {
            loadedSaveName = saveName;
        }

        public string GetSidecarPath(string saveName)
        {
            string folder = SaveFolderProvider != null ? SaveFolderProvider() : "";
            return Path.Combine(folder, saveName + SidecarExtension);
        }

        public void Export(string saveName)
        {
            if (string.IsNullOrEmpty(saveName)) return;
            loadedSaveName = saveName;
            string path = GetSidecarPath(saveName);
            string tmp = path + ".tmp";
            try
            {
                using (FileStream stream = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
                using (BinaryWriter w = new BinaryWriter(stream))
                {
                    w.Write(Magic);
                    w.Write(FormatVersion);
                    w.Write(DefaultPriority);
                    w.Write(GeneratorDefault);
                    w.Write(ExchangerDefault);
                    var snapshot = new List<KeyValuePair<int, PlanetPriorities>>(planets);
                    w.Write(snapshot.Count);
                    foreach (var planetPair in snapshot)
                    {
                        PlanetPriorities p = planetPair.Value;
                        var values = new List<KeyValuePair<long, int>>(p.Values);
                        var protoDefaults = new List<KeyValuePair<long, int>>(p.ProtoDefaults);
                        w.Write(planetPair.Key);
                        w.Write(values.Count);
                        foreach (var kv in values)
                        {
                            w.Write(kv.Key);
                            w.Write(kv.Value);
                        }
                        w.Write(protoDefaults.Count);
                        foreach (var kv in protoDefaults)
                        {
                            w.Write(kv.Key);
                            w.Write(kv.Value);
                        }
                    }
                    w.Flush();
                }
                if (File.Exists(path))
                {
                    try { File.Replace(tmp, path, null); }
                    catch (PlatformNotSupportedException)
                    {
                        File.Delete(path);
                        File.Move(tmp, path);
                    }
                    catch (IOException)
                    {
                        File.Delete(path);
                        File.Move(tmp, path);
                    }
                }
                else
                {
                    File.Move(tmp, path);
                }
                    HasData = true;
            }
            catch (Exception ex)
            {
                LogError("Could not write priority save data: " + ex);
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { /* best effort */ }
            }
        }

        /// <summary>Returns true when a valid sidecar was loaded.</summary>
        public bool Import(string saveName)
        {
            Clear();
            loadedSaveName = saveName;
            string path = GetSidecarPath(saveName);
            if (!File.Exists(path)) return false;
            try
            {
                using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (BinaryReader r = new BinaryReader(stream))
                {
                    if (r.ReadInt32() != Magic) throw new InvalidDataException("Bad magic");
                    int version = r.ReadInt32();
                    if (version != FormatVersion) throw new InvalidDataException("Unsupported version " + version);
                    r.ReadInt32(); // legacy global default; live values come from BepInEx config
                    r.ReadInt32(); // legacy generator default
                    r.ReadInt32(); // legacy exchanger default
                    long totalValues = 0;
                    long totalDefaults = 0;
                    int planetCount = r.ReadInt32();
                    if (planetCount < 0 || planetCount > 100000) throw new InvalidDataException("Bad planet count");
                    for (int i = 0; i < planetCount; i++)
                    {
                        int planetId = r.ReadInt32();
                        if (planetId <= 0) throw new InvalidDataException("Bad planet id");
                        PlanetPriorities p = GetPlanet(planetId, true);
                        int count = r.ReadInt32();
                        totalValues += count;
                        if (count < 0 || count > 2000000 || totalValues > 5000000) throw new InvalidDataException("Bad entity count");
                        for (int j = 0; j < count; j++)
                        {
                            long key = r.ReadInt64();
                            int value = r.ReadInt32();
                            p.Values[key] = value;
                        }
                        int defaults = r.ReadInt32();
                        totalDefaults += defaults;
                        if (defaults < 0 || defaults > 100000 || totalDefaults > 500000) throw new InvalidDataException("Bad defaults count");
                        for (int j = 0; j < defaults; j++)
                        {
                            long key = r.ReadInt64();
                            int value = r.ReadInt32();
                            p.ProtoDefaults[key] = value;
                        }
                    }
                }
                HasData = true;
                    LogInfo("Loaded power priorities for " + planets.Count + " planets.");
                return true;
            }
            catch (Exception ex)
            {
                LogError("Could not load priority save data; using defaults: " + ex.Message);
                planets.Clear();
                return false;
            }
        }

        public void RotateAutosave(string source, string destination)
        {
            try
            {
                string a = GetSidecarPath(source);
                string b = GetSidecarPath(destination);
                if (!File.Exists(a)) return;
                if (File.Exists(b)) File.Delete(b);
                File.Move(a, b);
            }
            catch (Exception ex) { LogWarning("Autosave priority rotation failed: " + ex.Message); }
        }

        public void Delete(string saveName)
        {
            try
            {
                string path = GetSidecarPath(saveName);
                if (File.Exists(path)) File.Delete(path);
                if (loadedSaveName == saveName) Clear();
            }
            catch (Exception ex) { LogWarning("Could not delete priority sidecar: " + ex.Message); }
        }
    }

    public struct FacilityRef
    {
        public int PlanetId;
        public int EntityId;
        public int ComponentId;
        public int ProtoId;
        public int NetworkId;
        public FacilityKind Kind;
        public string Name;
        public long Capacity;
        public int Priority;
    }
}
