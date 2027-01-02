namespace RanaPdfTool.Services.Imaging;

/// <summary>Small stream helpers shared by the header-only metadata readers.</summary>
internal static class HeaderIo
{
    public static int ReadFully(Stream stream, Span<byte> buffer)
    {
        int total = 0;
        while (total < buffer.Length)
        {
            int read = stream.Read(buffer[total..]);
            if (read == 0)
                break;
            total += read;
        }

        return total;
    }

    public static void Skip(Stream stream, long count)
    {
        if (count <= 0)
            return;
        if (stream.CanSeek)
        {
            _ = stream.Seek(count, SeekOrigin.Current);
            return;
        }

        Span<byte> buffer = stackalloc byte[512];
        while (count > 0)
        {
            int chunk = (int)Math.Min(count, buffer.Length);
            int read = stream.Read(buffer[..chunk]);
            if (read == 0)
                break;
            count -= read;
        }
    }
}
