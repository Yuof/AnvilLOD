using System.Buffers.Binary;
using PenguLOD.Textures.Bc;
using PenguLOD.Textures.Dds;

namespace PenguLOD.Textures;

/// <summary>
/// Object LOD shapes that have no NiAlphaProperty still get alpha-tested by the engine's LOD shader, so a diffuse texture whose
/// alpha channel carries something else (gloss, a height or mask, leftover paint) punches holes in the mesh. Vanilla and
/// DynDOLOD never show it because their LOD textures are atlases with opaque alpha; PenguLOD points at the full textures.
/// </summary>
public static class DdsAlpha
{
    /// <summary>Alpha below this counts as translucent. A few texels at 250+ are rounding noise from a lossy encoder.</summary>
    public const byte OpaqueAbove = 250;

    public const byte CutoutLow = 15, CutoutHigh = 240;

    private enum AlphaKind { Opaque, Cutout, Translucent }

    public static bool NeedsOpaqueCopy(byte[] dds) => Classify(dds) == AlphaKind.Translucent;

    public static bool IsCutout(byte[] dds) => Classify(dds) == AlphaKind.Cutout;

    /// <summary>True when any texel in the top mip has alpha below <see cref="OpaqueAbove"/>.</summary>
    public static bool IsTranslucent(byte[] dds) => Classify(dds, stopOnFirst: true) != AlphaKind.Opaque;

    private static AlphaKind Classify(byte[] dds, bool stopOnFirst = false)
    {
        var info = DdsFile.ReadInfo(dds);
        int below = 0, between = 0;
        bool Count(byte alpha)
        {
            if (alpha >= OpaqueAbove) return false;
            below++;
            if (alpha > CutoutLow && alpha < CutoutHigh) between++;
            return stopOnFirst;
        }

        if (info.Uncompressed)
        {
            if (!DdsFile.HasAlpha(dds, info)) return AlphaKind.Opaque;
            DdsFile.RequireTopMip(dds, info);
            ReadOnlySpan<byte> pixels = info.BitsPerPixel == 32
                ? dds.AsSpan(info.DataOffset, checked(info.Width * info.Height * 4))
                : DdsFile.DecodeTopMip(dds).Rgba;
            for (int i = 3; i < pixels.Length; i += 4)
                if (Count(pixels[i])) return AlphaKind.Translucent;
        }
        else
        {
            if (info.Format is BcFormat.Bc4 or BcFormat.Bc5) return AlphaKind.Opaque;
            var blocks = DdsFile.TopMipBlocks(dds, info);
            int blockBytes = info.Format.BlockBytes(), offset = 0;
            Span<byte> rgba = stackalloc byte[64];
            for (int y = 0; y < info.Height; y += 4)
            {
                PenguLOD.Core.Pipeline.RunLimits.Check();
                for (int x = 0; x < info.Width; x += 4, offset += blockBytes)
                {
                    var block = blocks.Slice(offset, blockBytes);
                    if (IsOpaqueBlock(block, info.Format)) continue;
                    BcDecoder.DecodeBlock(block, rgba, info.Format);
                    for (int row = 0; row < Math.Min(4, info.Height - y); row++)
                        for (int col = 0; col < Math.Min(4, info.Width - x); col++)
                            if (Count(rgba[(row * 4 + col) * 4 + 3])) return AlphaKind.Translucent;
                }
            }
        }
        if (below == 0) return AlphaKind.Opaque;
        return between * 2 < below ? AlphaKind.Cutout : AlphaKind.Translucent;
    }

    // Common opaque encodings can be classified without expanding colour channels.
    private static bool IsOpaqueBlock(ReadOnlySpan<byte> block, BcFormat format) => format switch
    {
        BcFormat.Bc1 => BinaryPrimitives.ReadUInt16LittleEndian(block) > BinaryPrimitives.ReadUInt16LittleEndian(block[2..]),
        BcFormat.Bc2 => BinaryPrimitives.ReadUInt64LittleEndian(block) == ulong.MaxValue,
        // Equal BC3 endpoints still allow a zero-alpha selector. A constant index of zero selects endpoint zero.
        BcFormat.Bc3 => block[0] >= OpaqueAbove && (block[0] > block[1] && block[1] >= OpaqueAbove ||
            (BinaryPrimitives.ReadUInt64LittleEndian(block) >> 16) == 0),
        BcFormat.Bc7 => (block[0] & 15) != 0, // modes 0–3 encode only RGB
        _ => false
    };

    /// <summary>
    /// A copy of the texture with alpha forced to 255. BC2/BC3 are patched block by block, so colours and mips stay byte-identical;
    /// BC7 and uncompressed files are decoded and written again as BC7 with a mip chain, shrunk to <paramref name="maxSize"/> at most.
    /// </summary>
    public static byte[] MakeOpaque(byte[] dds, int maxSize)
    {
        var info = DdsFile.ReadInfo(dds);
        if (!info.Uncompressed && info.Format is BcFormat.Bc2 or BcFormat.Bc3)
        {
            var copy = (byte[])dds.Clone();
            int step = 16;
            for (int o = info.DataOffset; o + step <= copy.Length; o += step)
            {
                if (info.Format == BcFormat.Bc3)
                {
                    copy[o] = 255; copy[o + 1] = 255; // both endpoints opaque
                    for (int k = 2; k < 8; k++) copy[o + k] = 0; // every index 0 = the first endpoint
                }
                else
                    for (int k = 0; k < 8; k++) copy[o + k] = 0xFF;
            }
            return copy;
        }

        var (rgba, w, h, _) = DdsFile.DecodeTopMip(dds);
        while (Math.Max(w, h) > maxSize && Math.Min(w, h) > 4)
            (rgba, w, h) = TreeAtlasBuilder.Downsample(rgba, w, h);
        for (int i = 3; i < rgba.Length; i += 4) rgba[i] = 255;
        bool srgb = LodTextureEncoding.IsSrgb(info);
        var aligned = LodTextureEncoding.BlockAligned(new(rgba, w, h), LodTextureEncoding.Channels.Color, srgb);
        (rgba, w, h) = (aligned.Pixels, aligned.Width, aligned.Height);

        var mips = new List<byte[]> { Bc7Encoder.EncodeImage(rgba, w, h) };
        int mw = w, mh = h;
        var level = rgba;
        while (mw > 4 || mh > 4)
        {
            (level, mw, mh) = TreeAtlasBuilder.Downsample(level, mw, mh);
            mips.Add(Bc7Encoder.EncodeImage(level, mw, mh));
        }
        using var ms = new MemoryStream();
        DdsFile.WriteBc7(ms, w, h, mips, srgb: srgb);
        return ms.ToArray();
    }
}
