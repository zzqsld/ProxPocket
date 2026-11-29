namespace ProxPocket.Core.Models;

public sealed record MfuInfo(
    string? Type,
    string? Uid,
    string? Lock,
    string? Otp,
    string? Version,
    string? Size,
    string? Signature,
    string? Counter,
    string? NdefContainer,
    string? NdefMemory);

public sealed record FelicaInfo(
    string? Idm,
    string? Code,
    string? NfcId2,
    string? MfgDate,
    string? Pmm,
    string? IcCode,
    string? Mrt,
    IReadOnlyList<string> SystemCodes)
{
    public bool HasCard => !string.IsNullOrWhiteSpace(Idm);
}

public sealed record EmrtdInfo(
    string? DocumentType,
    string? FormFactor,
    string? IssuingState,
    string? Nationality,
    string? Name,
    string? DocumentNumber,
    string? DateOfBirth,
    string? Sex,
    string? DateOfExpiry,
    string? OptionalElements,
    string? Communication,
    string? Authentication,
    string? Pace,
    string? AuthResult,
    string? Session,
    IReadOnlyList<string> Warnings)
{
    public bool HasIdentity => !string.IsNullOrWhiteSpace(DocumentNumber) || !string.IsNullOrWhiteSpace(Name);
}

public sealed record EmrtdAuthInput(
    string DocumentNumber,
    string DateOfBirth,
    string Expiry,
    string MrzLine2,
    string Can,
    bool ForcePace,
    bool ForceBac);

public sealed record SeosInfo(
    string? SelectedAdf,
    string? Encryption,
    string? Mac,
    string? StaticResponse,
    string? RandomIcc,
    string? Diversifier,
    string? PacsTag,
    string? PacsValue,
    string? ResponseCode,
    IReadOnlyList<string> Errors)
{
    public bool HasData => !string.IsNullOrWhiteSpace(SelectedAdf)
                           || !string.IsNullOrWhiteSpace(PacsValue)
                           || !string.IsNullOrWhiteSpace(Encryption);
}

public sealed record FmcosBalance(string Type, long Amount, string Hex);

public sealed record FmcosInfo(
    bool MasterFileSelected,
    string? StatusWord,
    string? DfName,
    string? IssuerId,
    string? Sfi,
    string? Fci);

public sealed record FmcosHistoryRow(
    int Record,
    string Date,
    string Time,
    string Type,
    string Amount,
    string OdLimit,
    string Serial,
    string Terminal);