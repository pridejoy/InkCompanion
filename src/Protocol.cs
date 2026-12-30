using System;
using System.Collections.Generic;

namespace InkCompanion;

// Wire format supported by the 400x300 two-plane configuration, not UC8159.
internal static class Protocol
{
    public const int Plane = 15000;
    public const string Service = "62750001-d828-918d-fb46-b6c11c675aec";
    public const string Rx = "62750002-d828-918d-fb46-b6c11c675aec";
    public const string Tx = "62750003-d828-918d-fb46-b6c11c675aec";

    public static bool Matches(string name, string id) =>
        id.Length == 4 && Array.TrueForAll(id.ToCharArray(), Uri.IsHexDigit) &&
        (string.Equals(name, "NRF_EPD_" + id, StringComparison.OrdinalIgnoreCase)
        || string.Equals(name, "EPD_" + id, StringComparison.OrdinalIgnoreCase));

    public static IEnumerable<byte[]> Packets(byte[] frame, int limit)
    {
        if (frame.Length != 2 * Plane || limit < 3 || limit > 244)
            throw new ArgumentException("无效画面或分包长度");
        for (int layer = 0; layer < 2; layer++)
        {
            for (int offset = 0; offset < Plane; offset += limit - 2)
            {
                int count = Math.Min(limit - 2, Plane - offset);
                byte[] packet = new byte[count + 2];
                packet[0] = 0x30;
                packet[1] = (byte)((layer == 0 ? 0x0F : 0) | (offset == 0 ? 0 : 0xF0));
                Buffer.BlockCopy(frame, layer * Plane + offset, packet, 2, count);
                yield return packet;
            }
        }
    }
}
