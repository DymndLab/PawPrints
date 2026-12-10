namespace Blueprint.Rendering;

sealed record FinalPng(PageSize Size, int Density, byte[] Rgb, ArraySegment<byte> Encoded)
{
    internal static FinalPng Prepare(Sheet sheet, string date, long retained, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var size = sheet.Options.OutputPage;
        if (sheet.Details.Any(d => d.SourceIssue != DetailSourceIssue.None))
            throw new InvalidOperationException("Resolve the affected exploded views before exporting.");
        long estimate = checked(24L * RenderMemory.RasterPixels(size.Width, size.Height) +
            8L * sheet.PixelWidth * sheet.PixelHeight);
        DrawingMemory.Current.Require("final-png", estimate, retained);
        RenderProgress.Report("Preparing final pixels");
        token.ThrowIfCancellationRequested();
        var content = sheet.Options.ContentOutput;
        var rgb = ImageResampling.ResizeRgb(CompanyTitleBlock.StampExportDate(sheet, date, token),
            sheet.PixelWidth, sheet.PixelHeight, content.Width, content.Height, token);
        if (size != content)
        {
            var padded = new byte[checked(size.Width * size.Height * 3)];
            var color = SheetLayout.Colors(sheet.Options.Theme).Paper;
            var inset = sheet.Options.WallpaperInsets;
            int stride = size.Width * 3, contentStride = content.Width * 3;
            var paperRow = new byte[stride];
            for (int x = 0; x < stride; x += 3)
            {
                paperRow[x] = (byte)color.X;
                paperRow[x + 1] = (byte)color.Y;
                paperRow[x + 2] = (byte)color.Z;
            }
            for (int y = 0; y < size.Height; y++)
            {
                token.ThrowIfCancellationRequested();
                int start = y * stride;
                Buffer.BlockCopy(paperRow, 0, padded, start, stride);
                int sourceY = y - inset.Top;
                if (sourceY >= 0 && sourceY < content.Height)
                    Buffer.BlockCopy(rgb, sourceY * contentStride, padded, start + inset.Left * 3, contentStride);
            }
            rgb = padded;
        }
        int density = (int)Math.Round(PrintScale.Density(sheet.Options) * (double)content.Width / sheet.PixelWidth);
        DrawingMemory.Current.StageCompleted?.Invoke("Final pixels prepared");
        return Encode(size, rgb, density, token);
    }

    static FinalPng Encode(PageSize size, byte[] rgb, int density, CancellationToken token)
    {
        RenderProgress.Report("Encoding PNG");
        using var stream = new MemoryStream();
        Png.Encode(stream, size.Width, size.Height, rgb, density, token);
        if (!stream.TryGetBuffer(out var bytes)) throw new InvalidOperationException("PNG buffer unavailable.");
        DrawingMemory.Current.StageCompleted?.Invoke("PNG encoded");
        return new(size, density, rgb, bytes);
    }

    internal FinalPng Smaller(long target, CancellationToken token, long retained = 0)
    {
        if (target < 1) throw new ArgumentOutOfRangeException(nameof(target));
        DrawingMemory.Current.Require("smaller-png", 24L * Size.Width * Size.Height, retained);
        var candidate = this;
        for (int i = 0; i < 4 && candidate.Encoded.Count > target; i++)
        {
            token.ThrowIfCancellationRequested();
            double ratio = Math.Min(.85, .9 * Math.Sqrt((double)target / candidate.Encoded.Count));
            int width = Math.Max(1, (int)(candidate.Size.Width * ratio));
            int height = Math.Max(1, (int)Math.Round((double)Size.Height * width / Size.Width));
            var rgb = ImageResampling.ResizeRgb(Rgb, Size.Width, Size.Height, width, height, token);
            candidate = Encode(new(width, height), rgb, Math.Max(1, (int)Math.Round((double)Density * width / Size.Width)), token);
        }
        return candidate;
    }

    internal PendingPng Stage(string folder, string title, CancellationToken token)
    {
        Blueprint.Storage.ExportPreferences.RequireExistingFolder(folder);
        string stem = $"PawPrints-{PrintFiles.SafeStem(title)}-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}";
        var pending = new PendingPng(Path.Combine(folder, stem + ".partial"), Path.Combine(folder, stem + ".png"));
        using var output = new FileStream(pending.Temp, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            var bytes = Encoded.AsSpan();
            while (!bytes.IsEmpty)
            {
                token.ThrowIfCancellationRequested();
                int count = Math.Min(bytes.Length, 64 * 1024);
                output.Write(bytes[..count]);
                bytes = bytes[count..];
            }
            output.Dispose();
            return pending;
        }
        catch { output.Dispose(); pending.Dispose(); throw; }
    }
}

sealed record PendingPng(string Temp, string Target) : IDisposable
{
    public string Publish()
    {
        File.Move(Temp, Target, false);
        return Target;
    }

    public void Dispose() => File.Delete(Temp);
}
