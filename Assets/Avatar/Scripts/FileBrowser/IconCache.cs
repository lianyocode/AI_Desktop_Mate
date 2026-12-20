using System.Collections.Generic;
using UnityEngine;

namespace WindowsDesktopScene.FileBrowsing
{
    /// <summary>Keeps recently used icon/thumbnail textures so revisiting a folder is instant.</summary>
    public static class IconCache
    {
        const int MaxTextures = 300;
        static readonly Dictionary<string, Texture2D> textures = new Dictionary<string, Texture2D>();
        static readonly LinkedList<string> order = new LinkedList<string>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            textures.Clear();
            order.Clear();
        }

        public static Texture2D Get(ShellItem item, int size)
        {
            if (item == null) return null;
            string key = item.ParsingPath + "|" + size;
            if (textures.TryGetValue(key, out var tex) && tex != null)
            {
                order.Remove(key);
                order.AddLast(key);
                return tex;
            }

            tex = item.GetImage(size);
            if (tex == null) return null;
            tex.name = item.Name;
            textures[key] = tex;
            order.AddLast(key);

            while (order.Count > MaxTextures)
            {
                string oldest = order.First.Value;
                order.RemoveFirst();
                if (textures.TryGetValue(oldest, out var old) && old != null) Object.Destroy(old);
                textures.Remove(oldest);
            }
            return tex;
        }
    }
}
