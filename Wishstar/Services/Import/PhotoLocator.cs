using SkiaSharp;

namespace Wishstar.Services.Import {
    /// <summary>
    /// Finds the product photo in a screenshot without any ML: on a downsampled copy, pixels that differ from
    /// the page background (with all recognized text blanked out) are grouped into connected regions, and the
    /// largest photo-shaped region that is not covered in text wins. Buttons and bars are rejected by shape,
    /// icons and thumbnails by size.
    /// </summary>
    public static class PhotoLocator {
        private const int WorkSize = 420;
        private const int ColorThreshold = 34;   // sum of |dR|+|dG|+|dB| to count as "not background"
        private const double MinAreaFraction = 0.035;
        private const double MinAspect = 0.3, MaxAspect = 3.2;

        public static SKRectI? Locate(SKBitmap screenshot, IReadOnlyList<OcrLine> text) {
            float scale = Math.Min(1f, (float)WorkSize / Math.Max(screenshot.Width, screenshot.Height));
            int w = Math.Max(1, (int)(screenshot.Width * scale));
            int h = Math.Max(1, (int)(screenshot.Height * scale));

            using SKBitmap small = screenshot.Resize(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear))
                ?? throw new InvalidOperationException("Unable to downscale screenshot.");
            SKColor[] pixels = small.Pixels;

            SKColor background = DominantColor(pixels);
            var mask = new bool[w * h];
            for (int i = 0; i < pixels.Length; i++) {
                SKColor c = pixels[i];
                mask[i] = Math.Abs(c.Red - background.Red) + Math.Abs(c.Green - background.Green) + Math.Abs(c.Blue - background.Blue) > ColorThreshold;
            }

            RemoveDividers(mask, w, h);

            // Page text is not the photo: blank out every recognized line (slightly enlarged). Print on the product
            // or its packaging stays, otherwise it would tear the photo apart. Text on a plain color inside a region
            // (button, info box) still counts as text below.
            var textMask = new bool[w * h];
            var pageText = new bool[w * h];
            foreach (var line in text) {
                int pad = (int)Math.Ceiling(line.Height * 0.2 * scale) + 1;
                int x0 = (int)(line.Box.Left * scale) - pad, y0 = (int)(line.Box.Top * scale) - pad;
                int x1 = (int)Math.Ceiling(line.Box.Right * scale) + pad, y1 = (int)Math.Ceiling(line.Box.Bottom * scale) + pad;
                bool onPage = !IsSurroundedByContent(mask, w, h, x0 + pad, y0 + pad, x1 - pad, y1 - pad);
                if (onPage) {
                    Fill(pageText, w, h, x0, y0, x1, y1, true);
                }

                if (onPage || IsOnPlainColor(screenshot, line.Box)) {
                    Fill(textMask, w, h, x0, y0, x1, y1, true);
                }
            }

            for (int i = 0; i < mask.Length; i++) {
                if (pageText[i]) {
                    mask[i] = false;
                }
            }

            bool[] openMask = (bool[])mask.Clone();

            // Close small gaps so a product made of several parts (or with thin outlines) becomes one region.
            int radius = Math.Max(2, w / 90);
            mask = Erode(Dilate(mask, w, h, radius), w, h, radius);

            var regions = Label(mask, w, h);
            double imageArea = (double)w * h;

            Region? best = null;
            double bestScore = 0;
            foreach (var region in regions) {
                int rw = region.Right - region.Left + 1, rh = region.Bottom - region.Top + 1;
                double area = (double)rw * rh;
                double aspect = (double)rw / rh;
                if (area < imageArea * MinAreaFraction || aspect < MinAspect || aspect > MaxAspect || area > imageArea * 0.92) {
                    continue;
                }

                double fill = region.Pixels / area;
                double textCoverage = CountInRect(textMask, w, region) / area;
                if (textCoverage > 0.35) {
                    continue; // a text block or banner, not a photo
                }

                double score = area * (0.4 + Math.Min(fill, 0.8)) * (1 - textCoverage * 1.5);
                if (score > bestScore) {
                    bestScore = score;
                    best = region;
                }
            }

            if (best == null) {
                return null;
            }

            // Pull in nearby parts of the same product (e.g. a shadow or a detached cable) that are smaller.
            var merged = best;
            int reach = (int)(Math.Max(w, h) * 0.03);
            foreach (var region in regions) {
                if (region == best || region.Pixels > best.Pixels) {
                    continue;
                }

                bool near = region.Left <= merged.Right + reach && region.Right >= merged.Left - reach
                    && region.Top <= merged.Bottom + reach && region.Bottom >= merged.Top - reach;
                int rw = region.Right - region.Left + 1, rh = region.Bottom - region.Top + 1;
                bool textHeavy = CountInRect(textMask, w, region) > rw * rh * 0.2;
                if (near && !textHeavy) {
                    merged = merged.Union(region);
                }
            }

            // Closing gaps can glue a neighbouring strip (e.g. the thumbnail column next to a gallery photo)
            // onto the photo: cut off narrow edge strips that are separated by a clean background gap.
            merged = TrimEdgeStrips(openMask, w, merged);

            // Back to screenshot pixels.
            float inv = 1f / scale;
            var rect = new SKRectI(
                Math.Max(0, (int)(merged.Left * inv)),
                Math.Max(0, (int)(merged.Top * inv)),
                Math.Min(screenshot.Width, (int)((merged.Right + 1) * inv)),
                Math.Min(screenshot.Height, (int)((merged.Bottom + 1) * inv)));
            if (rect.Width <= 16 || rect.Height <= 16) {
                return null;
            }

            // A full photo is used exactly as found, otherwise the page around it would show up at the edges.
            rect = TrimBars(screenshot, rect);
            List<SKColor> border = BorderPixels(screenshot, rect);
            if (border.Count(c => IsClose(c, background)) < border.Count * 0.1) {
                return rect;
            }

            // A product cut out on the page background gets a little breathing room, but no text from around it.
            int padX = (int)(rect.Width * 0.04), padY = (int)(rect.Height * 0.04);
            var sameColumn = text.Where(l => l.Box.Left < rect.Right && l.Box.Right > rect.Left).ToList();
            int textAbove = sameColumn.Where(l => l.Box.MidY < rect.Top).Select(l => l.Box.Bottom).DefaultIfEmpty(0).Max();
            int textBelow = sameColumn.Where(l => l.Box.MidY > rect.Bottom).Select(l => l.Box.Top).DefaultIfEmpty(screenshot.Height).Min();
            return new SKRectI(Math.Max(0, rect.Left - padX), Math.Clamp(textAbove, Math.Max(0, rect.Top - padY), rect.Top),
                Math.Min(screenshot.Width, rect.Right + padX), Math.Clamp(textBelow, rect.Bottom, Math.Min(screenshot.Height, rect.Bottom + padY)));
        }

        /// <summary>
        /// Crops the photo. When the crop has a plain border (product on a white/grey backdrop) it is padded
        /// with that color to the 4:3 card format, so the whole product stays visible on the wishlist.
        /// </summary>
        public static SKBitmap Crop(SKBitmap screenshot, SKRectI rect) {
            var cropped = new SKBitmap(rect.Width, rect.Height, screenshot.ColorType, screenshot.AlphaType);
            using (var canvas = new SKCanvas(cropped)) {
                canvas.DrawBitmap(screenshot, rect, new SKRect(0, 0, rect.Width, rect.Height));
            }

            if (!TryGetPlainBorder(cropped, out SKColor border)) {
                return cropped;
            }

            const double target = 4.0 / 3.0;
            double aspect = (double)cropped.Width / cropped.Height;
            int width = cropped.Width, height = cropped.Height;
            if (aspect < target) {
                width = (int)Math.Round(height * target);
            } else if (aspect > target * 1.05) {
                height = (int)Math.Round(width / target);
            } else {
                return cropped;
            }

            var padded = new SKBitmap(width, height, cropped.ColorType, cropped.AlphaType);
            using (var canvas = new SKCanvas(padded)) {
                canvas.Clear(border);
                canvas.DrawBitmap(cropped, (width - cropped.Width) / 2f, (height - cropped.Height) / 2f);
            }

            cropped.Dispose();
            return padded;
        }

        private static List<SKColor> BorderPixels(SKBitmap bitmap, SKRectI rect) {
            var samples = new List<SKColor>();
            int step = Math.Max(1, Math.Max(rect.Width, rect.Height) / 60);
            for (int x = rect.Left; x < rect.Right; x += step) {
                samples.Add(bitmap.GetPixel(x, rect.Top));
                samples.Add(bitmap.GetPixel(x, rect.Bottom - 1));
            }

            for (int y = rect.Top; y < rect.Bottom; y += step) {
                samples.Add(bitmap.GetPixel(rect.Left, y));
                samples.Add(bitmap.GetPixel(rect.Right - 1, y));
            }

            return samples;
        }

        private static bool TryGetPlainBorder(SKBitmap bitmap, out SKColor color) {
            List<SKColor> samples = BorderPixels(bitmap, new SKRectI(0, 0, bitmap.Width, bitmap.Height));

            // Plain when most of the border has one color; a shadow or a corner of the product may touch it.
            var dominant = samples.GroupBy(c => (c.Red >> 4, c.Green >> 4, c.Blue >> 4)).OrderByDescending(g => g.Count()).First().First();
            var close = samples.Where(c => IsClose(c, dominant)).ToList();
            color = new SKColor((byte)close.Average(c => c.Red), (byte)close.Average(c => c.Green), (byte)close.Average(c => c.Blue));
            return close.Count >= samples.Count * 0.8;
        }

        /// <summary>Clears thin page-wide lines (e.g. below the shop header), which would be glued to a photo next to them.</summary>
        private static void RemoveDividers(bool[] mask, int w, int h) {
            const int MaxThickness = 2;
            int[] filled = [.. Enumerable.Range(0, h).Select(y => mask.AsSpan(y * w, w).Count(true))];
            for (int y = 0; y < h; y++) {
                bool Sparse(int row) => row < 0 || row >= h || filled[row] < w * 0.7;
                if (filled[y] > w * 0.95 && Sparse(y - MaxThickness) && Sparse(y + MaxThickness)) {
                    Array.Clear(mask, y * w, w);
                }
            }
        }

        private static bool IsOnPlainColor(SKBitmap screenshot, SKRectI box) {
            using var probe = new SKBitmap();
            return box.IntersectsWith(screenshot.Info.Rect) && screenshot.ExtractSubset(probe, SKRectI.Intersect(box, screenshot.Info.Rect))
                && TryGetPlainBorder(probe, out _);
        }

        /// <summary>
        /// Cuts plain bars beside a photo: leftover page background or the letterbox of a gallery (buttons and badges on
        /// it are tolerated). Only cuts where the photo starts abruptly along the whole side, so the backdrop of a
        /// cut-out product stays.
        /// </summary>
        private static SKRectI TrimBars(SKBitmap bitmap, SKRectI rect) {
            // Two rounds: a strip of page background can be followed by a letterbox.
            for (int round = 0; round < 2; round++) {
                rect.Left += BarSize(rect.Width, rect.Height, (i, j) => bitmap.GetPixel(rect.Left + i, rect.Top + j));
                rect.Right -= BarSize(rect.Width, rect.Height, (i, j) => bitmap.GetPixel(rect.Right - 1 - i, rect.Top + j));
                rect.Top += BarSize(rect.Height, rect.Width, (i, j) => bitmap.GetPixel(rect.Left + j, rect.Top + i));
                rect.Bottom -= BarSize(rect.Height, rect.Width, (i, j) => bitmap.GetPixel(rect.Left + j, rect.Bottom - 1 - i));
            }

            return rect;
        }

        /// <param name="depth">Size of the photo across the bar.</param>
        /// <param name="length">Size of the photo along the bar.</param>
        /// <param name="pixel">Pixel at (distance from the edge, position along the edge).</param>
        private static int BarSize(int depth, int length, Func<int, int, SKColor> pixel) {
            const int MaxSoftEdge = 3;
            SKColor bar = Enumerable.Range(0, length).Select(j => pixel(0, j)).GroupBy(c => c).MaxBy(g => g.Count())!.Key;
            double BarShare(int i) => Enumerable.Range(0, length).Count(j => IsClose(pixel(i, j), bar)) / (double)length;

            int limit = depth * 3 / 10, size = 0;
            while (size < limit && BarShare(size) >= 0.7) size++;
            if (size == 0 || size == limit) {
                return 0;
            }

            for (int i = size; i <= size + MaxSoftEdge; i++) {
                if (BarShare(i) <= 0.1) {
                    return i;
                }
            }

            return 0;
        }

        private static bool IsClose(SKColor a, SKColor b) {
            return Math.Abs(a.Red - b.Red) + Math.Abs(a.Green - b.Green) + Math.Abs(a.Blue - b.Blue) < 30;
        }

        private static SKColor DominantColor(SKColor[] pixels) {
            var counts = new Dictionary<int, int>();
            for (int i = 0; i < pixels.Length; i += 3) {
                SKColor c = pixels[i];
                int key = (c.Red >> 3) << 10 | (c.Green >> 3) << 5 | (c.Blue >> 3);
                counts[key] = counts.GetValueOrDefault(key) + 1;
            }

            int top = counts.MaxBy(kv => kv.Value).Key;
            return new SKColor((byte)(((top >> 10) & 31) << 3 | 4), (byte)(((top >> 5) & 31) << 3 | 4), (byte)((top & 31) << 3 | 4));
        }

        private sealed record Region(int Left, int Top, int Right, int Bottom, int Pixels) {
            public Region Union(Region other) => new(Math.Min(Left, other.Left), Math.Min(Top, other.Top),
                Math.Max(Right, other.Right), Math.Max(Bottom, other.Bottom), Pixels + other.Pixels);
        }

        private static Region TrimEdgeStrips(bool[] mask, int w, Region r) {
            const double MaxStrip = 0.3;
            for (int pass = 0; pass < 4; pass++) {
                int width = r.Right - r.Left + 1, height = r.Bottom - r.Top + 1;
                bool[] emptyColumns = new bool[width], emptyRows = new bool[height];
                for (int x = 0; x < width; x++) {
                    int count = 0;
                    for (int y = r.Top; y <= r.Bottom; y++) if (mask[y * w + r.Left + x]) count++;
                    emptyColumns[x] = count <= height * 0.02;
                }

                for (int y = 0; y < height; y++) {
                    int count = 0;
                    for (int x = r.Left; x <= r.Right; x++) if (mask[(r.Top + y) * w + x]) count++;
                    emptyRows[y] = count <= width * 0.02;
                }

                int cutLeft = FindStripCut(emptyColumns, MaxStrip, fromStart: true);
                int cutRight = FindStripCut(emptyColumns, MaxStrip, fromStart: false);
                int cutTop = FindStripCut(emptyRows, MaxStrip, fromStart: true);
                int cutBottom = FindStripCut(emptyRows, MaxStrip, fromStart: false);
                if (cutLeft + cutRight + cutTop + cutBottom == 0) {
                    break;
                }

                r = r with { Left = r.Left + cutLeft, Right = r.Right - cutRight, Top = r.Top + cutTop, Bottom = r.Bottom - cutBottom };
            }

            return r;
        }

        /// <summary>
        /// Returns how many lines to cut so that a content strip at the edge, followed by an empty gap, is removed
        /// (0 if there is none within <paramref name="maxFraction"/> of the size).
        /// </summary>
        private static int FindStripCut(bool[] empty, double maxFraction, bool fromStart) {
            int n = empty.Length, limit = (int)(n * maxFraction);
            int Index(int i) => fromStart ? i : n - 1 - i;

            int i = 0;
            while (i < limit && empty[Index(i)]) i++;          // leading empty lines (already background)
            int stripStart = i;
            while (i < limit && !empty[Index(i)]) i++;         // the strip itself
            if (i == stripStart || i >= limit) {
                return 0;
            }

            int gapStart = i;
            while (i < n && empty[Index(i)]) i++;              // the separating gap
            return i > gapStart && i < n ? i : 0;
        }

        private static List<Region> Label(bool[] mask, int w, int h) {
            var regions = new List<Region>();
            var seen = new bool[mask.Length];
            var queue = new Queue<int>();
            for (int start = 0; start < mask.Length; start++) {
                if (!mask[start] || seen[start]) {
                    continue;
                }

                int left = int.MaxValue, top = int.MaxValue, right = 0, bottom = 0, count = 0;
                seen[start] = true;
                queue.Enqueue(start);
                while (queue.Count > 0) {
                    int i = queue.Dequeue();
                    int x = i % w, y = i / w;
                    count++;
                    left = Math.Min(left, x); right = Math.Max(right, x);
                    top = Math.Min(top, y); bottom = Math.Max(bottom, y);

                    if (x > 0) Visit(i - 1);
                    if (x < w - 1) Visit(i + 1);
                    if (y > 0) Visit(i - w);
                    if (y < h - 1) Visit(i + w);
                }

                regions.Add(new Region(left, top, right, bottom, count));
            }

            return regions;

            void Visit(int n) {
                if (mask[n] && !seen[n]) {
                    seen[n] = true;
                    queue.Enqueue(n);
                }
            }
        }

        // Separable square dilation/erosion using running sums (fast enough at this resolution).
        private static bool[] Dilate(bool[] src, int w, int h, int r) => Morph(src, w, h, r, dilate: true);
        private static bool[] Erode(bool[] src, int w, int h, int r) => Morph(src, w, h, r, dilate: false);

        private static bool[] Morph(bool[] src, int w, int h, int r, bool dilate) {
            var tmp = new bool[src.Length];
            var dst = new bool[src.Length];
            for (int y = 0; y < h; y++) {
                for (int x = 0; x < w; x++) {
                    bool v = !dilate;
                    for (int k = Math.Max(0, x - r); k <= Math.Min(w - 1, x + r); k++) {
                        if (src[y * w + k] == dilate) { v = dilate; break; }
                    }
                    tmp[y * w + x] = v;
                }
            }

            for (int x = 0; x < w; x++) {
                for (int y = 0; y < h; y++) {
                    bool v = !dilate;
                    for (int k = Math.Max(0, y - r); k <= Math.Min(h - 1, y + r); k++) {
                        if (tmp[k * w + x] == dilate) { v = dilate; break; }
                    }
                    dst[y * w + x] = v;
                }
            }

            return dst;
        }

        private static void Fill(bool[] mask, int w, int h, int x0, int y0, int x1, int y1, bool value) {
            for (int y = Math.Max(0, y0); y < Math.Min(h, y1); y++) {
                for (int x = Math.Max(0, x0); x < Math.Min(w, x1); x++) {
                    mask[y * w + x] = value;
                }
            }
        }

        /// <summary>
        /// True if a text box mostly differs from the page background along its long edges and center line, i.e. the text
        /// is on a photo or a colored box. (One long edge may lie outside, for a logo at the very top of a photo, and the
        /// short edges don't count, as the box of a slanted logo reaches past the sides of the product.)
        /// </summary>
        private static bool IsSurroundedByContent(bool[] mask, int w, int h, int x0, int y0, int x1, int y1) {
            x0 = Math.Clamp(x0, 0, w - 1); x1 = Math.Clamp(x1 - 1, x0, w - 1);
            y0 = Math.Clamp(y0, 0, h - 1); y1 = Math.Clamp(y1 - 1, y0, h - 1);
            bool horizontal = x1 - x0 >= y1 - y0;
            int length = horizontal ? x1 - x0 + 1 : y1 - y0 + 1;
            int content = 0;
            for (int i = 0; i < length; i++) {
                if (mask[horizontal ? y0 * w + x0 + i : (y0 + i) * w + x0]) content++;
                if (mask[horizontal ? (y0 + y1) / 2 * w + x0 + i : (y0 + i) * w + (x0 + x1) / 2]) content++;
                if (mask[horizontal ? y1 * w + x0 + i : (y0 + i) * w + x1]) content++;
            }

            return content > length * 3 * 0.6;
        }

        private static int CountInRect(bool[] mask, int w, Region r) {
            int count = 0;
            for (int y = r.Top; y <= r.Bottom; y++) {
                for (int x = r.Left; x <= r.Right; x++) {
                    if (mask[y * w + x]) count++;
                }
            }

            return count;
        }
    }
}
