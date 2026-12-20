// Unit icons for the Unlocks tab, read from the player's own game files. The client ships no game art:
// it opens the game's texture archive (a zip) and decodes the .dds icons with Pfim.
using Pfim;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SupComClient
{
    /// <summary>Unit icons and their background frames, cached once decoded. Every lookup returns null if
    /// the archive or the icon can't be read, so the tab falls back to text.</summary>
    public sealed class UnitIcons
    {
        const string IconFolder = "textures/ui/common/icons/units/";

        readonly ZipArchive? archive;
        // Entry name in lower case -> entry; the archive mixes "XSB1102_icon.dds" and "xaa0306_icon.dds".
        readonly Dictionary<string, ZipArchiveEntry> entries = new Dictionary<string, ZipArchiveEntry>();
        readonly Dictionary<string, ImageSource?> cache = new Dictionary<string, ImageSource?>();

        /// <summary>Opens the first of the archives that exists and can be read.</summary>
        public UnitIcons(IEnumerable<string> archivePaths)
        {
            foreach (string path in archivePaths.Where(File.Exists))
            {
                try
                {
                    archive = ZipFile.OpenRead(path);
                    foreach (ZipArchiveEntry entry in archive.Entries)
                    {
                        string name = entry.FullName.Replace('\\', '/').ToLowerInvariant();
                        if (name.StartsWith(IconFolder)) entries[name] = entry;
                    }
                    Source = path;
                    return;
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
                {
                    archive?.Dispose();
                    archive = null;
                    entries.Clear();
                }
            }
        }

        /// <summary>The archive the icons come from; empty if none could be opened.</summary>
        public string Source { get; } = "";

        /// <summary>The icon of a unit, e.g. "uel0202".</summary>
        public ImageSource? Unit(string id) => Load(id.ToLowerInvariant() + "_icon.dds");

        /// <summary>The frame the game draws behind a unit's icon in its build menu.</summary>
        public ImageSource? Background(UnitCategory category) => Load(category switch
        {
            UnitCategory.Air => "air_up.dds",
            UnitCategory.Naval => "sea_up.dds",
            _ => "land_up.dds",
        });

        ImageSource? Load(string file)
        {
            if (cache.TryGetValue(file, out ImageSource? cached)) return cached;
            ImageSource? image = null;
            if (entries.TryGetValue(IconFolder + file, out ZipArchiveEntry? entry))
            {
                try
                {
                    image = Decode(entry);
                }
                catch (Exception)
                {
                    // A file Pfim can't read: show the unit without an icon.
                    image = null;
                }
            }
            cache[file] = image;
            return image;
        }

        static ImageSource? Decode(ZipArchiveEntry entry)
        {
            using MemoryStream data = new MemoryStream();
            using (Stream stream = entry.Open()) stream.CopyTo(data);
            data.Position = 0;
            using IImage dds = Pfimage.FromStream(data);
            PixelFormat? format = dds.Format switch
            {
                // Pfim's byte order is blue, green, red (alpha), which is what WPF calls Bgra32 / Bgr24.
                ImageFormat.Rgba32 => PixelFormats.Bgra32,
                ImageFormat.Rgb24 => PixelFormats.Bgr24,
                _ => null,
            };
            if (format == null) return null;
            BitmapSource bitmap = BitmapSource.Create(dds.Width, dds.Height, 96, 96, format.Value, null, dds.Data, dds.Stride);
            bitmap.Freeze();
            return bitmap;
        }
    }
}
