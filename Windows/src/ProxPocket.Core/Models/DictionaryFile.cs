namespace ProxPocket.Core.Models;

public sealed record DictionaryFile(
    string Name,
    string Path,
    string Kind,
    long Bytes,
    int KeyCount);
