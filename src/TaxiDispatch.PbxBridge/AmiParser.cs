namespace TaxiDispatch.PbxBridge;

/// <summary>
/// Asterisk Manager Interface (AMI) wire format: "Key: Value" lines, a message ends with an empty line.
/// The greeting ("Asterisk Call Manager/x.y") has no colon and is skipped. Keys are case-insensitive.
/// </summary>
public sealed class AmiParser
{
    private Dictionary<string, string>? _current;

    /// <summary>Feeds one line (without CR/LF); returns the finished message on the empty line that ends it.</summary>
    public IReadOnlyDictionary<string, string>? Feed(string line)
    {
        if (line.Length == 0)
        {
            var done = _current;
            _current = null;
            return done;
        }
        var colon = line.IndexOf(':');
        if (colon <= 0) return null; // greeting or garbage
        _current ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        // repeated keys (rare, e.g. ChanVariable) keep the first value
        _current.TryAdd(line[..colon].Trim(), line[(colon + 1)..].Trim());
        return null;
    }

    /// <summary>An action as sent to Asterisk.</summary>
    public static string Format(params (string Key, string Value)[] fields) =>
        string.Concat(fields.Select(f => $"{f.Key}: {f.Value}\r\n")) + "\r\n";
}
