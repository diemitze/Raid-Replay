using System;
using System.Collections.Generic;

namespace RaidReplay
{
    // One container can have several independent grids. Coordinates are in cells.
    internal sealed class GearLayout
    {
        internal sealed class Section
        {
            public readonly int Width, Height;
            public readonly List<(Gear Item, int X, int Y, int W, int H, bool Turn)> Items =
                new List<(Gear, int, int, int, int, bool)>();
            readonly bool[,] used;
            public Section(int width, int height)
            {
                Width = width;
                Height = height;
                used = new bool[width, height];
            }

            internal bool Place(Gear item, int x, int y, bool turn)
            {
                int w = Math.Max(1, turn ? item.Height : item.Width);
                int h = Math.Max(1, turn ? item.Width : item.Height);
                if (x < 0 || y < 0 || w > Width - x || h > Height - y) return false;
                for (int j = y; j < y + h; ++j)
                    for (int i = x; i < x + w; ++i)
                        if (used[i,j]) return false;
                for (int j = y; j < y + h; ++j)
                    for (int i = x; i < x + w; ++i) used[i,j] = true;
                Items.Add((item, x, y, w, h, turn));
                return true;
            }

            internal bool Fit(Gear item)
            {
                for (int y = 0; y < Height; ++y)
                    for (int x = 0; x < Width; ++x)
                        if (Place(item, x, y, false) || (item.Width != item.Height && Place(item, x, y, true)))
                            return true;
                return false;
            }
        }

        public readonly List<Section> Sections = new List<Section>();
        public readonly Gear[] Special = new Gear[3];
        public readonly Gear Owner;

        public GearLayout(Gear owner, bool pockets = false)
        {
            Owner = owner;
            if (owner?.Grids != null)
                foreach (var grid in owner.Grids)
                {
                    if (Sections.Count == 32) break;
                    if (grid == null || grid.Width < 1 || grid.Width > 16 || grid.Height < 1 || grid.Height > 24) break;
                    Sections.Add(new Section(grid.Width, grid.Height));
                }
            if (pockets && Sections.Count == 0)
                for (int i = 0; i < 4; i++) Sections.Add(new Section(1, 1));
            if (owner?.Children == null) return;

            var unplaced = new List<Gear>();
            foreach (var child in owner.Children)
            {
                if (child == null) continue;
                if (pockets && child.Special >= 0 && child.Special < Special.Length)
                    Special[child.Special] = child;
                else if (child.Slot == "Установлено")
                {
                    if (pockets && child.Special < 0)
                    {
                        int free = Array.IndexOf(Special, null);
                        if (free >= 0) Special[free] = child;
                    }
                }
                else if (child.Grid < 0 || child.Grid >= Sections.Count ||
                         !Sections[child.Grid].Place(child, child.X, child.Y, child.Rotated))
                    unplaced.Add(child);
            }

            // Older recordings have a list only. Keep the original order of equally sized items.
            foreach (var item in System.Linq.Enumerable.OrderByDescending(unplaced, g => (long)g.Width * g.Height))
            {
                if (Sections.Exists(s => s.Fit(item))) continue;
                // Missing template or non-standard capacity. The full list is always available on click.
                if (Sections.Count >= 32) break;
                var fallback = new Section(pockets ? 1 : 4, pockets ? 1 : Math.Min(8, Math.Max(2, item.Height)));
                if (fallback.Fit(item)) Sections.Add(fallback);
            }
        }
    }
}
