// Saved settings with a name. Which Frame Generation runs is not saved here, because that needs a restart.
using System;
using System.Collections.Generic;
using UnityEngine;

#pragma warning disable UAL0010, UAL0013 // static values stay when Play mode starts again

namespace FrameBoost
{
    public static class FrameBoostPresets
    {
        const string PrefsKey = "FrameBoost.Presets";

        [Serializable]
        class Entry
        {
            public string name;
            public string json;
        }

        [Serializable]
        class Store
        {
            public string active = "";
            public List<Entry> presets = new List<Entry>();
        }

        static Store s_store;
        static readonly List<string> s_names = new List<string>();

        public static IReadOnlyList<string> Names
        {
            get { EnsureLoaded(); return s_names; }
        }

        /// <summary>null if no preset is active.</summary>
        public static string Active
        {
            get { EnsureLoaded(); return string.IsNullOrEmpty(s_store.active) ? null : s_store.active; }
        }

        public static bool IsModified
        {
            get
            {
                Entry e = Find(Active);
                return e != null && e.json != JsonUtility.ToJson(FrameBoostRuntime.Settings);
            }
        }

        public static void Save(string name)
        {
            name = name?.Trim();
            if (string.IsNullOrEmpty(name))
                throw new ArgumentException("Preset name is empty", nameof(name));
            EnsureLoaded();
            Entry e = Find(name);
            if (e == null)
            {
                e = new Entry { name = name };
                s_store.presets.Add(e);
            }
            e.json = JsonUtility.ToJson(FrameBoostRuntime.Settings);
            s_store.active = name;
            Persist();
        }

        public static bool Load(string name)
        {
            Entry e = Find(name);
            if (e == null)
                return false;
            FrameBoostSettings s = FrameBoostRuntime.Settings;
            JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(new FrameBoostSettings()), s);
            JsonUtility.FromJsonOverwrite(e.json, s);
            s_store.active = e.name;
            Persist();
            FrameBoostRuntime.RequestHistoryReset();
            FrameBoostRuntime.Apply();
            return true;
        }

        /// <summary>1 = next preset, -1 = the one before. Starts over at the end.</summary>
        public static bool Cycle(int step)
        {
            EnsureLoaded();
            int n = s_names.Count;
            if (n == 0)
                return false;
            int i = s_names.IndexOf(Active ?? "");
            i = i < 0 ? (step >= 0 ? 0 : n - 1) : ((i + step) % n + n) % n;
            return Load(s_names[i]);
        }

        public static bool Delete(string name)
        {
            Entry e = Find(name);
            if (e == null)
                return false;
            s_store.presets.Remove(e);
            if (s_store.active == e.name)
                s_store.active = "";
            Persist();
            return true;
        }

        static Entry Find(string name)
        {
            EnsureLoaded();
            if (string.IsNullOrEmpty(name))
                return null;
            foreach (Entry e in s_store.presets)
                if (e.name == name)
                    return e;
            return null;
        }

        static void EnsureLoaded()
        {
            if (s_store != null)
                return;
            s_store = new Store();
            string json = PlayerPrefs.GetString(PrefsKey, "");
            if (!string.IsNullOrEmpty(json))
            {
                try
                {
                    JsonUtility.FromJsonOverwrite(json, s_store);
                }
                catch (Exception)
                {
                    s_store = new Store();
                }
            }
            s_store.presets.RemoveAll(e => e == null || string.IsNullOrEmpty(e.name) || string.IsNullOrEmpty(e.json));
            RebuildNames();
        }

        static void Persist()
        {
            RebuildNames();
            PlayerPrefs.SetString(PrefsKey, JsonUtility.ToJson(s_store));
            PlayerPrefs.Save();
        }

        static void RebuildNames()
        {
            s_names.Clear();
            foreach (Entry e in s_store.presets)
                s_names.Add(e.name);
        }
    }
}
