using System.Buffers.Binary;

namespace Snipit.Core;

/// <summary>The supported packed WAVEFORMATEX/WAVEFORMATEXTENSIBLE mix descriptors.</summary>
public readonly record struct WasapiMixFormat(int Tag, int Channels, int SampleRate, int Bits)
{
    public const int HeaderSize = 18;
    private const int ExtensibleSize = 22;
    private const int Pcm = 1, Float = 3, Extensible = 0xfffe;
    private static readonly Guid PcmSubtype = new("00000001-0000-0010-8000-00aa00389b71");
    private static readonly Guid FloatSubtype = new("00000003-0000-0010-8000-00aa00389b71");

    public static bool TryGetDescriptorSize(ReadOnlySpan<byte> header, out int size)
    {
        size = 0;
        if (header.Length < HeaderSize) return false;
        ushort tag = BinaryPrimitives.ReadUInt16LittleEndian(header);
        ushort extra = BinaryPrimitives.ReadUInt16LittleEndian(header[16..]);
        if (tag == Extensible)
        {
            // cbSize counts only bytes after the packed 18-byte WAVEFORMATEX;
            // the required extension is 2 valid bits + 4 mask + 16 GUID = 22.
            if (extra < ExtensibleSize || extra > 4096) return false;
            size = HeaderSize + extra;
        }
        else if (tag is Pcm or Float) size = HeaderSize;
        else return false;
        return true;
    }

    public static bool TryParse(ReadOnlySpan<byte> bytes, out WasapiMixFormat format)
    {
        format = default;
        if (!TryGetDescriptorSize(bytes, out int required) || bytes.Length < required) return false;
        int tag = BinaryPrimitives.ReadUInt16LittleEndian(bytes);
        int channels = BinaryPrimitives.ReadUInt16LittleEndian(bytes[2..]);
        uint sampleRate = BinaryPrimitives.ReadUInt32LittleEndian(bytes[4..]);
        uint byteRate = BinaryPrimitives.ReadUInt32LittleEndian(bytes[8..]);
        int align = BinaryPrimitives.ReadUInt16LittleEndian(bytes[12..]);
        int bits = BinaryPrimitives.ReadUInt16LittleEndian(bytes[14..]);
        if (tag == Extensible)
        {
            int validBits = BinaryPrimitives.ReadUInt16LittleEndian(bytes[18..]);
            var subtype = new Guid(bytes.Slice(24, 16));
            if (validBits < 1 || validBits > bits) return false;
            if (subtype == PcmSubtype) tag = Pcm;
            else if (subtype == FloatSubtype && validBits == 32) tag = Float;
            else return false;
        }
        // The existing converter supports PCM16/32 (valid PCM bits are MSB-aligned)
        // and float32. Decline other formats rather than silently producing zeros.
        if (!(tag == Pcm && bits is 16 or 32 || tag == Float && bits == 32)) return false;
        if (channels < 1 || sampleRate is < 8000 or > 192000 || align != channels * (bits / 8)
            || byteRate != (ulong)sampleRate * (uint)align) return false;
        format = new WasapiMixFormat(tag, channels, (int)sampleRate, bits);
        return true;
    }
}
