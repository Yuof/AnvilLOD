using System.Buffers.Binary;
using PenguLOD.Textures.Bc;

namespace PenguLOD.Textures.Dds;

/// <summary>
/// Minimal DDS reader/writer: 2D textures, BC1/2/3/4/5/7, 16/24/32-bit uncompressed and 8/16-bit luminance or alpha, legacy or DX10 headers.
/// Reading decodes the top mip to RGBA8; writing produces BC7 (DX10 header) with a full mip chain.
/// </summary>
public static class DdsFile
{
    private const uint Magic = 0x20534444; // "DDS "
    private const int HeaderSize = 124;

    /// <param name="Luminance">A legacy luminance or alpha-only format (L8, A8L8, A8): one grey value and/or alpha per texel.</param>
    public sealed record Info(int Width, int Height, int MipCount, BcFormat Format, bool Uncompressed, bool Bgra, int DataOffset, int DxgiFormat, int BitsPerPixel = 32,
        bool Luminance = false);

    public static Info ReadInfo(ReadOnlySpan<byte> file)
    {
        if (file.Length < 128 || BinaryPrimitives.ReadUInt32LittleEndian(file) != Magic)
            throw new InvalidDataException("Not a DDS file.");
        int height = BinaryPrimitives.ReadInt32LittleEndian(file[12..]);
        int width = BinaryPrimitives.ReadInt32LittleEndian(file[16..]);
        if (width <= 0 || height <= 0 || (long)width * height > int.MaxValue / 4)
            throw new InvalidDataException("Invalid DDS dimensions.");
        int mips = Math.Max(1, BinaryPrimitives.ReadInt32LittleEndian(file[28..]));

        // DDS_PIXELFORMAT at offset 76
        uint pfFlags = BinaryPrimitives.ReadUInt32LittleEndian(file[80..]);
        uint fourCC = BinaryPrimitives.ReadUInt32LittleEndian(file[84..]);
        int bitCount = BinaryPrimitives.ReadInt32LittleEndian(file[88..]);
        uint rMask = BinaryPrimitives.ReadUInt32LittleEndian(file[92..]);

        int offset = 4 + HeaderSize;
        string cc = System.Text.Encoding.ASCII.GetString(file.Slice(84, 4));
        if ((pfFlags & 0x4) != 0) // DDPF_FOURCC
        {
            switch (cc)
            {
                case "DXT1": return new(width, height, mips, BcFormat.Bc1, false, false, offset, 71);
                case "DXT2" or "DXT3": return new(width, height, mips, BcFormat.Bc2, false, false, offset, 74);
                case "DXT4" or "DXT5": return new(width, height, mips, BcFormat.Bc3, false, false, offset, 77);
                case "ATI1" or "BC4U": return new(width, height, mips, BcFormat.Bc4, false, false, offset, 80);
                case "ATI2" or "BC5U": return new(width, height, mips, BcFormat.Bc5, false, false, offset, 83);
                case "DX10":
                    if (file.Length < 148) throw new InvalidDataException("Truncated DDS DX10 header.");
                    int dxgi = BinaryPrimitives.ReadInt32LittleEndian(file[128..]);
                    offset += 20;
                    return dxgi switch
                    {
                        70 or 71 or 72 => new(width, height, mips, BcFormat.Bc1, false, false, offset, dxgi),
                        73 or 74 or 75 => new(width, height, mips, BcFormat.Bc2, false, false, offset, dxgi),
                        76 or 77 or 78 => new(width, height, mips, BcFormat.Bc3, false, false, offset, dxgi),
                        79 or 80 or 81 => new(width, height, mips, BcFormat.Bc4, false, false, offset, dxgi),
                        82 or 83 or 84 => new(width, height, mips, BcFormat.Bc5, false, false, offset, dxgi),
                        97 or 98 or 99 => new(width, height, mips, BcFormat.Bc7, false, false, offset, dxgi),
                        27 or 28 or 29 => new(width, height, mips, BcFormat.None, true, false, offset, dxgi),
                        87 or 88 or 90 or 91 => new(width, height, mips, BcFormat.None, true, true, offset, dxgi),
                        85 or 86 or 115 => new(width, height, mips, BcFormat.None, true, false, offset, dxgi, 16),
                        _ => throw new NotSupportedException($"DXGI format {dxgi} is not supported."),
                    };
                default: throw new NotSupportedException($"DDS FourCC '{cc}' is not supported.");
            }
        }
        // DDPF_LUMINANCE (L8, A8L8) and DDPF_ALPHA (A8), as some older landscape and mod textures are saved.
        if ((pfFlags & (0x20000 | 0x2)) != 0 && bitCount is 8 or 16)
            return new(width, height, mips, BcFormat.None, true, false, offset, 0, bitCount, Luminance: true);
        if (bitCount == 32)
            return new(width, height, mips, BcFormat.None, true, rMask == 0x00FF0000, offset, rMask == 0x00FF0000 ? 87 : 28);
        if (bitCount is 16 or 24 && (pfFlags & 0x40) != 0)
            return new(width, height, mips, BcFormat.None, true, rMask == 0x00FF0000, offset, 0, bitCount);
        throw new NotSupportedException($"DDS pixel format ({bitCount}-bit, flags 0x{pfFlags:X}) is not supported.");
    }

    /// <summary>
    /// False for formats whose fourth channel is padding: 24-bit RGB, DXGI B8G8R8X8, and legacy 32-bit files without the
    /// alpha-pixels flag or alpha mask (X8R8G8B8 often stores zero there).
    /// </summary>
    public static bool HasAlpha(ReadOnlySpan<byte> file, Info info)
    {
        if (!info.Uncompressed) return true;
        if (info.BitsPerPixel == 24 || info.DxgiFormat is 88 or 85) return false;
        if (info.DataOffset != 4 + HeaderSize) return true;
        uint pfFlags = BinaryPrimitives.ReadUInt32LittleEndian(file[80..]), aMask = BinaryPrimitives.ReadUInt32LittleEndian(file[104..]);
        return (pfFlags & (info.Luminance ? 0x3u : 0x1u)) != 0 && aMask != 0;   // DDPF_ALPHAPIXELS, or DDPF_ALPHA for A8
    }

    /// <summary>Channel masks of a 16- or 24-bit packed format: from the legacy header, or implied by a DXGI format.
    /// The alpha mask is zero when the format has none.</summary>
    private static (uint R, uint G, uint B, uint A) PackedMasks(ReadOnlySpan<byte> file, Info info) => info.DxgiFormat switch
    {
        85 => (0xF800, 0x07E0, 0x001F, 0),            // B5G6R5
        86 => (0x7C00, 0x03E0, 0x001F, 0x8000),       // B5G5R5A1
        115 => (0x0F00, 0x00F0, 0x000F, 0xF000),      // B4G4R4A4
        _ => (BinaryPrimitives.ReadUInt32LittleEndian(file[92..]), BinaryPrimitives.ReadUInt32LittleEndian(file[96..]),
            BinaryPrimitives.ReadUInt32LittleEndian(file[100..]), HasAlpha(file, info) ? BinaryPrimitives.ReadUInt32LittleEndian(file[104..]) : 0),
    };

    /// <summary>Decodes the top mip level to RGBA8.</summary>
    public static (byte[] Rgba, int Width, int Height, Info Info) DecodeTopMip(byte[] file)
    {
        var info = ReadInfo(file);
        var data = file.AsSpan(info.DataOffset);
        if (info.Uncompressed)
        {
            if (info.Luminance)
            {
                int size = info.BitsPerPixel / 8;
                int pitch = checked(info.Width * size);
                if ((BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(8)) & 8) != 0)
                    pitch = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(20));
                if (pitch < info.Width * size || (long)pitch * info.Height > data.Length)
                    throw new InvalidDataException($"Truncated or invalid {info.BitsPerPixel}-bit DDS rows.");
                uint lMask = BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(92)), aMask = HasAlpha(file, info) ? BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(104)) : 0;
                uint limit = size == 1 ? 0xffu : 0xffffu;
                if (lMask > limit || aMask > limit || (lMask == 0 && aMask == 0)) throw new InvalidDataException($"Invalid {info.BitsPerPixel}-bit DDS channel mask.");
                static byte Value(uint pixel, uint mask)
                {
                    int shift = System.Numerics.BitOperations.TrailingZeroCount(mask);
                    uint max = mask >> shift;
                    return (byte)((((pixel & mask) >> shift) * 255UL + max / 2) / max);
                }
                var grey = new byte[checked(info.Width * info.Height * 4)];
                for (int y = 0; y < info.Height; y++)
                {
                    PenguLOD.Core.Pipeline.RunLimits.Check();
                    for (int x = 0; x < info.Width; x++)
                    {
                        int src = y * pitch + x * size, dst = (y * info.Width + x) * 4;
                        uint pixel = size == 1 ? data[src] : (uint)(data[src] | data[src + 1] << 8);
                        byte l = lMask == 0 ? (byte)255 : Value(pixel, lMask);   // A8: white with the stored alpha
                        grey[dst] = grey[dst + 1] = grey[dst + 2] = l;
                        grey[dst + 3] = aMask == 0 ? (byte)255 : Value(pixel, aMask);
                    }
                }
                return (grey, info.Width, info.Height, info);
            }
            if (info.BitsPerPixel is 16 or 24)
            {
                int size = info.BitsPerPixel / 8;
                int pitch = checked(info.Width * size);
                if ((BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(8)) & 8) != 0)
                    pitch = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(20));
                if (pitch < info.Width * size || (long)pitch * info.Height > data.Length)
                    throw new InvalidDataException($"Truncated or invalid {info.BitsPerPixel}-bit DDS rows.");
                var (rMask, gMask, bMask, aMask) = PackedMasks(file, info);
                uint limit = info.BitsPerPixel == 16 ? 0xffffu : 0xffffffu;
                foreach (uint mask in new[] { rMask, gMask, bMask })
                    if (mask == 0 || mask > limit) throw new InvalidDataException($"Invalid {info.BitsPerPixel}-bit DDS channel mask.");
                if (aMask > limit) throw new InvalidDataException($"Invalid {info.BitsPerPixel}-bit DDS channel mask.");
                static byte Channel(uint pixel, uint mask)
                {
                    int shift = System.Numerics.BitOperations.TrailingZeroCount(mask);
                    uint max = mask >> shift, value = (pixel & mask) >> shift;
                    return (byte)((value * 255UL + max / 2) / max);
                }
                var expanded = new byte[checked(info.Width * info.Height * 4)];
                for (int y = 0; y < info.Height; y++)
                {
                    PenguLOD.Core.Pipeline.RunLimits.Check();
                    for (int x = 0; x < info.Width; x++)
                    {
                        int src = y * pitch + x * size, dst = (y * info.Width + x) * 4;
                        uint pixel = (uint)(data[src] | data[src + 1] << 8);
                        if (size == 3) pixel |= (uint)data[src + 2] << 16;
                        expanded[dst] = Channel(pixel, rMask); expanded[dst + 1] = Channel(pixel, gMask);
                        expanded[dst + 2] = Channel(pixel, bMask); expanded[dst + 3] = aMask == 0 ? (byte)255 : Channel(pixel, aMask);
                    }
                }
                return (expanded, info.Width, info.Height, info);
            }
            long bytes = (long)info.Width * info.Height * 4;
            if (bytes > data.Length) throw new InvalidDataException($"Truncated texture: {info.Width}x{info.Height} needs {bytes:N0} bytes, the file has {data.Length:N0}.");
            var rgba = data[..(int)bytes].ToArray();
            if (info.Bgra)
                for (int i = 0; i < rgba.Length; i += 4) (rgba[i], rgba[i + 2]) = (rgba[i + 2], rgba[i]);
            if (!HasAlpha(file, info)) // BGRX and legacy X8 formats: the fourth byte is padding
                for (int i = 3; i < rgba.Length; i += 4) rgba[i] = 255;
            return (rgba, info.Width, info.Height, info);
        }
        return (BcDecoder.DecodeImage(data, info.Width, info.Height, info.Format), info.Width, info.Height, info);
    }

    // The smallest stored level of a block-compressed file that is still at least minWidth x minHeight; the top mip otherwise.
    public static (byte[] Rgba, int Width, int Height, Info Info) DecodeMip(byte[] file, int minWidth, int minHeight)
    {
        var info = ReadInfo(file);
        if (info.Uncompressed) return DecodeTopMip(file);
        long Bytes(int w, int h) => (long)((w + 3) / 4) * ((h + 3) / 4) * info.Format.BlockBytes();
        int width = info.Width, height = info.Height;
        long offset = info.DataOffset;
        for (int mip = 1; mip < info.MipCount; mip++)
        {
            int w = Math.Max(1, width / 2), h = Math.Max(1, height / 2);
            long next = offset + Bytes(width, height);
            if (w < minWidth || h < minHeight || next + Bytes(w, h) > file.Length) break;
            (width, height, offset) = (w, h, next);
        }
        return (BcDecoder.DecodeImage(file.AsSpan((int)offset), width, height, info.Format), width, height, info);
    }

    /// <summary>Throws <see cref="InvalidDataException"/> when the file is too short to hold its top mip.</summary>
    public static void RequireTopMip(byte[] file, Info info)
    {
        long bytes = info.Uncompressed
            ? (long)info.Width * info.Height * (info.BitsPerPixel / 8)
            : (long)((info.Width + 3) / 4) * ((info.Height + 3) / 4) * info.Format.BlockBytes();
        if (info.DataOffset + bytes > file.Length)
            throw new InvalidDataException($"Truncated texture: the top mip needs {bytes:N0} bytes, the file has {file.Length - info.DataOffset:N0}.");
    }

    /// <summary>The raw blocks of the top mip of a block-compressed file.</summary>
    public static ReadOnlySpan<byte> TopMipBlocks(byte[] file, Info info)
    {
        long bytes = (long)((info.Width + 3) / 4) * ((info.Height + 3) / 4) * info.Format.BlockBytes();
        if (info.DataOffset + bytes > file.Length) throw new InvalidDataException($"Truncated texture: the top mip needs {bytes:N0} bytes.");
        return file.AsSpan(info.DataOffset, (int)bytes);
    }

    /// <summary>Writes a BC7 DDS (DX10 header). <paramref name="mips"/> are the compressed levels, largest first.</summary>
    public static void WriteBc7(Stream output, int width, int height, IReadOnlyList<byte[]> mips, bool srgb = false) =>
        WriteDx10(output, width, height, mips, srgb ? 99 : 98);

    /// <summary>Writes a BC1 / DXT1 DDS (DX10 header, 4 bpp).</summary>
    public static void WriteBc1(Stream output, int width, int height, IReadOnlyList<byte[]> mips, bool srgb = false) =>
        WriteDx10(output, width, height, mips, srgb ? 72 : 71);

    /// <summary>Writes a BC5 DDS (DX10 header, 8 bpp 2-channel normal).</summary>
    public static void WriteBc5(Stream output, int width, int height, IReadOnlyList<byte[]> mips) =>
        WriteDx10(output, width, height, mips, 83);

    private static void WriteDx10(Stream output, int width, int height, IReadOnlyList<byte[]> mips, int dxgiFormat)
    {
        Span<byte> h = stackalloc byte[4 + HeaderSize + 20];
        h.Clear();
        BinaryPrimitives.WriteUInt32LittleEndian(h, Magic);
        var hdr = h[4..];
        BinaryPrimitives.WriteInt32LittleEndian(hdr, HeaderSize);
        // DDSD_CAPS | HEIGHT | WIDTH | PIXELFORMAT | MIPMAPCOUNT | LINEARSIZE
        BinaryPrimitives.WriteUInt32LittleEndian(hdr[4..], 0x1 | 0x2 | 0x4 | 0x1000 | 0x20000 | 0x80000);
        BinaryPrimitives.WriteInt32LittleEndian(hdr[8..], height);
        BinaryPrimitives.WriteInt32LittleEndian(hdr[12..], width);
        BinaryPrimitives.WriteInt32LittleEndian(hdr[16..], mips[0].Length);
        BinaryPrimitives.WriteInt32LittleEndian(hdr[20..], 1);
        BinaryPrimitives.WriteInt32LittleEndian(hdr[24..], mips.Count);
        // pixel format at 72
        BinaryPrimitives.WriteInt32LittleEndian(hdr[72..], 32);
        BinaryPrimitives.WriteUInt32LittleEndian(hdr[76..], 0x4); // DDPF_FOURCC
        "DX10"u8.CopyTo(hdr[80..]);
        // caps: COMPLEX | TEXTURE | MIPMAP
        BinaryPrimitives.WriteUInt32LittleEndian(hdr[104..], 0x8 | 0x1000 | 0x400000);
        var dx10 = h[(4 + HeaderSize)..];
        BinaryPrimitives.WriteInt32LittleEndian(dx10, dxgiFormat);
        BinaryPrimitives.WriteInt32LittleEndian(dx10[4..], 3); // TEXTURE2D
        BinaryPrimitives.WriteInt32LittleEndian(dx10[8..], 0);
        BinaryPrimitives.WriteInt32LittleEndian(dx10[12..], 1); // array size
        BinaryPrimitives.WriteInt32LittleEndian(dx10[16..], 0);
        output.Write(h);
        foreach (var m in mips) output.Write(m);
    }
}
