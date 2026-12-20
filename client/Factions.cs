// The four factions: their numbers, names and icons, in one place.
using System;

namespace SupComClient
{
    /// <summary>Faction numbers and names. The numbers follow FACTIONS in the apworld's data.py: 0 UEF, 1 Cybran,
    /// 2 Aeon, 3 Seraphim. They are part of the location ids and of ap_state.lua, so never reorder them.</summary>
    public static class Factions
    {
        static readonly string[] Names = { "UEF", "Cybran", "Aeon", "Seraphim" };

        /// <summary>The faction's name, as in item names, location names and the seed's grid, e.g. "Seraphim".</summary>
        public static string Name(int faction) => Names[faction];

        /// <summary>The number of the faction with this name; -1 if there is none.</summary>
        public static int FromName(string name) => Array.IndexOf(Names, name);

        /// <summary>The faction's icon, built into the program: "pack" addresses are files inside the program.</summary>
        public static Uri IconUri(int faction) => new Uri("pack://application:,,,/" + Name(faction).ToLowerInvariant() + ".png");
    }
}
