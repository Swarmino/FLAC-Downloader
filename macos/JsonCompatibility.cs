using System.Text.Json;

namespace System.Web.Script.Serialization;

// Preserve the upstream serializer's dictionary/array representation and size limits.
internal sealed class JavaScriptSerializer
{
    public int MaxJsonLength { get; set; } = 2097152;
    public int RecursionLimit { get; set; } = 100;

    private JsonSerializerOptions Options => new()
    {
        MaxDepth = RecursionLimit,
        IncludeFields = true,
        PropertyNameCaseInsensitive = true
    };

    private void CheckLength(string text)
    {
        if (text.Length > MaxJsonLength) throw new ArgumentException("JSON exceeds the size limit.");
    }

    public string Serialize(object value)
    {
        string text = JsonSerializer.Serialize(value, Options);
        CheckLength(text);
        return text;
    }

    public T Deserialize<T>(string text)
    {
        CheckLength(text);
        try { return JsonSerializer.Deserialize<T>(text, Options); }
        catch (JsonException ex) { throw new ArgumentException("Invalid JSON.", ex); }
    }

    public object DeserializeObject(string text)
    {
        CheckLength(text);
        try
        {
            using var document = JsonDocument.Parse(text, new JsonDocumentOptions { MaxDepth = RecursionLimit });
            return ConvertElement(document.RootElement);
        }
        catch (JsonException ex) { throw new ArgumentException("Invalid JSON.", ex); }
    }

    private static object ConvertElement(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Object => element.EnumerateObject().ToDictionary(p => p.Name, p => ConvertElement(p.Value)),
        JsonValueKind.Array => element.EnumerateArray().Select(ConvertElement).ToArray(),
        JsonValueKind.String => element.GetString(),
        JsonValueKind.Number when element.TryGetInt32(out int n) => n,
        JsonValueKind.Number when element.TryGetInt64(out long n) => n,
        JsonValueKind.Number => element.GetDouble(),
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        _ => null
    };
}
