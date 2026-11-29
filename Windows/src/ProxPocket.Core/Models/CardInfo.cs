namespace ProxPocket.Core.Models;

public sealed record CardInfo(
    string Protocol,
    string? Uid,
    string? Atqa,
    string? Sak,
    string? Atr,
    string? TypeGuess,
    string? TagText,
    int BlockSize = 16,
    int BlockCount = 0);
