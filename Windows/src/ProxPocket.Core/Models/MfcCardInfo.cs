namespace ProxPocket.Core.Models;

public enum MfcMagicKind
{
    Unknown,
    None,
    Gen1a,
    Gen2,
    Gen3,
    Gen4
}

public enum MfcPrngKind
{
    Unknown,
    Weak,
    Hard,
    Fail
}

public enum MfcNonceKind
{
    Unknown,
    Normal,
    Static,
    SuperStatic,
    StaticEncrypted
}

/// <summary>`hf mf info` 的解析结果：卡片指纹、魔法卡能力、PRNG/nonce 类型、已试出的扇区密钥。</summary>
public sealed class MfcCardInfo
{
    public string? Uid { get; set; }
    public string? Atqa { get; set; }
    public string? Sak { get; set; }
    public string? Fingerprint { get; set; }
    public string? BackdoorKey { get; set; }
    public bool BackdoorUnknown { get; set; }

    /// <summary>固件报 `Backdoor key..... same as key A/B`：后门键类型可用扇区 0 的 A/B 密钥认证。</summary>
    public bool BackdoorSameAsKnownKey { get; set; }
    public MfcMagicKind Magic { get; set; } = MfcMagicKind.Unknown;
    public MfcPrngKind Prng { get; set; } = MfcPrngKind.Unknown;
    public MfcNonceKind Nonce { get; set; } = MfcNonceKind.Unknown;
    public int UserKeyCount { get; set; }
    public Dictionary<int, (string? KeyA, string? KeyB)> KnownKeys { get; } = [];

    public string MagicText => Magic switch
    {
        MfcMagicKind.Gen1a => "Gen 1a",
        MfcMagicKind.Gen2 => "Gen 2",
        MfcMagicKind.Gen3 => "Gen 3",
        MfcMagicKind.Gen4 => "Gen 4",
        MfcMagicKind.None => "无",
        _ => "未知"
    };

    public string PrngText => Prng switch
    {
        MfcPrngKind.Weak => "弱 PRNG",
        MfcPrngKind.Hard => "强 PRNG",
        MfcPrngKind.Fail => "PRNG 探测失败",
        _ => "PRNG 未知"
    };

    public string NonceText => Nonce switch
    {
        MfcNonceKind.Static => "静态 nonce",
        MfcNonceKind.SuperStatic => "静态 nonce（nested 也静态）",
        MfcNonceKind.StaticEncrypted => "FM11RF08S 静态加密 nonce",
        MfcNonceKind.Normal => "普通 nonce",
        _ => ""
    };
}