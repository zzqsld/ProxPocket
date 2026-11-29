namespace ProxPocket.Core.Services;

/// <summary>
/// M1 块 0（卡号块）的 BCC 校验。4 字节卡号：字节 0-3 是 UID，字节 4 是 BCC = UID0^UID1^UID2^UID3。
/// 7 字节卡号：字节 0 是级联标志 0x88 + UID 前 3 字节，BCC = 0x88^UID0^UID1^UID2（UID 后 4 字节在第二次防冲突里，不在块 0）。
/// BCC 写错的卡片无法通过防冲突，读卡器认不到卡，只能用后门指令救回——写块 0 前必须过这道检查。
/// </summary>
public static class MifareBlock0
{
    public static byte ComputeBcc4(ReadOnlySpan<byte> uid4) => (byte)(uid4[0] ^ uid4[1] ^ uid4[2] ^ uid4[3]);

    /// <summary>校验块 0。长度不是 16 时返回 null（无法判定，不挡写入）。</summary>
    public static BccCheck? Check(byte[]? block0)
    {
        if (block0 is null || block0.Length != 16) return null;
        var cascade = block0[0] == 0x88;
        var expected = cascade
            ? (byte)(0x88 ^ block0[1] ^ block0[2] ^ block0[3])
            : ComputeBcc4(block0);
        var uid = cascade ? HexUtil.ToHex(block0.AsSpan(1, 3)) : HexUtil.ToHex(block0.AsSpan(0, 4));
        return new BccCheck(expected, block0[4], cascade, uid);
    }

    /// <summary>返回修正 BCC 后的块 0 副本（其余字节不动）。无法判定时原样返回。</summary>
    public static byte[] Fix(byte[] block0)
    {
        var check = Check(block0);
        var fixedBlock = (byte[])block0.Clone();
        if (check is not null) fixedBlock[4] = check.ExpectedBcc;
        return fixedBlock;
    }
}

public sealed record BccCheck(byte ExpectedBcc, byte ActualBcc, bool CascadeTag, string UidPart)
{
    public bool Ok => ExpectedBcc == ActualBcc;
}
