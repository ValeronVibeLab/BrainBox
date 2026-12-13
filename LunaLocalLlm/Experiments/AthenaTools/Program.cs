using System.Text.Json;
using System.Text.Json.Nodes;
using System.Net.Http.Json;

const string baseUrl = "http://127.0.0.1:57931";
var runRoot = Path.Combine(AppContext.BaseDirectory, "Sandbox", DateTime.UtcNow.ToString("yyyyMMdd-HHmmss"));
Directory.CreateDirectory(runRoot);

Console.WriteLine($"Sandbox: {runRoot}");
using var client = new HttpClient { BaseAddress = new Uri(baseUrl), Timeout = TimeSpan.FromMinutes(10) };

var tools = new[]
{
    Tool("list_files", "Returns file names in the isolated project.", new { type = "object", properties = new { }, additionalProperties = false }),
    Tool("read_file", "Reads a UTF-8 text file from the isolated project.", new { type = "object", properties = new { path = new { type = "string" } }, required = new[] { "path" }, additionalProperties = false }),
    Tool("write_file", "Creates a new UTF-8 .py, .txt or .md file. It never overwrites an existing file.", new { type = "object", properties = new { path = new { type = "string" }, content = new { type = "string" } }, required = new[] { "path", "content" }, additionalProperties = false }),
    Tool("replace_text", "Replaces one exact unique fragment in an existing UTF-8 text file.", new { type = "object", properties = new { path = new { type = "string" }, old_text = new { type = "string" }, new_text = new { type = "string" } }, required = new[] { "path", "old_text", "new_text" }, additionalProperties = false })
};

var messages = new List<object>
{
    new { role = "system", content = "You are a careful local coding assistant. Use only the supplied tools. Work only in the provided isolated project. First create math_utils.py containing a function add(a, b) that returns a + b. Then create app.py that imports add and prints add(2, 3). Read both files. Finally modify only add so it returns a + b + 1, preserving the rest of math_utils.py. Read it again and give a short Russian summary." },
    new { role = "user", content = "Выполни тестовый проект последовательно. Не объясняй план вместо вызова инструментов." }
};

for (var turn = 0; turn < 12; turn++)
{
    var payload = new { model = "local", messages, tools, tool_choice = "auto", stream = false, temperature = 0.1, max_tokens = 700, chat_template_kwargs = new { enable_thinking = false } };
    using var request = new HttpRequestMessage(HttpMethod.Post, "/v1/chat/completions") { Content = JsonContent.Create(payload) };
    using var response = await client.SendAsync(request);
    var responseText = await response.Content.ReadAsStringAsync();
    File.WriteAllText(Path.Combine(runRoot, $"response-{turn:D2}.json"), responseText);
    response.EnsureSuccessStatusCode();

    using var responseJson = JsonDocument.Parse(responseText);
    var message = responseJson.RootElement.GetProperty("choices")[0].GetProperty("message");
    var assistant = JsonNode.Parse(message.GetRawText())!;
    messages.Add(assistant);

    if (!message.TryGetProperty("tool_calls", out var calls) || calls.ValueKind != JsonValueKind.Array || calls.GetArrayLength() == 0)
    {
        Console.WriteLine("Final model message:");
        Console.WriteLine(message.TryGetProperty("content", out var content) ? content.GetString() : "<empty>");
        break;
    }

    foreach (var call in calls.EnumerateArray())
    {
        var id = call.GetProperty("id").GetString() ?? Guid.NewGuid().ToString("N");
        var function = call.GetProperty("function");
        var name = function.GetProperty("name").GetString() ?? "";
        var callArguments = JsonDocument.Parse(function.GetProperty("arguments").GetString() ?? "{}").RootElement;
        var result = Execute(name, callArguments, runRoot);
        Console.WriteLine($"{name}: {result}");
        messages.Add(new { role = "tool", tool_call_id = id, content = result });
    }
}

var mathPath = Path.Combine(runRoot, "math_utils.py");
var appPath = Path.Combine(runRoot, "app.py");
var passed = File.Exists(mathPath) && File.Exists(appPath)
    && File.ReadAllText(mathPath).Contains("return a + b + 1", StringComparison.Ordinal)
    && File.ReadAllText(appPath).Contains("from math_utils import add", StringComparison.Ordinal);
Console.WriteLine(passed ? "RESULT: PASS" : "RESULT: INCOMPLETE");
Environment.ExitCode = passed ? 0 : 2;

static object Tool(string name, string description, object parameters) => new { type = "function", function = new { name, description, parameters } };

static string Execute(string name, JsonElement args, string root)
{
    try
    {
        var path = name == "list_files" ? root : SafePath(root, args.GetProperty("path").GetString() ?? "");
        return name switch
        {
            "list_files" => JsonSerializer.Serialize(Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Select(file => Path.GetRelativePath(root, file)).Order()),
            "read_file" => File.Exists(path) ? File.ReadAllText(path) : "ERROR: file not found",
            "write_file" => WriteNew(path, args.GetProperty("content").GetString() ?? ""),
            "replace_text" => Replace(path, args.GetProperty("old_text").GetString() ?? "", args.GetProperty("new_text").GetString() ?? ""),
            _ => "ERROR: unsupported tool"
        };
    }
    catch (Exception ex) { return $"ERROR: {ex.Message}"; }
}

static string SafePath(string root, string relative)
{
    if (Path.IsPathRooted(relative) || string.IsNullOrWhiteSpace(relative)) throw new InvalidOperationException("relative path required");
    var full = Path.GetFullPath(Path.Combine(root, relative));
    var prefix = Path.GetFullPath(root) + Path.DirectorySeparatorChar;
    if (!full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("path outside sandbox");
    var extension = Path.GetExtension(full);
    if (extension is not ".py" and not ".txt" and not ".md") throw new InvalidOperationException("extension is not allowed");
    return full;
}

static string WriteNew(string path, string content)
{
    if (File.Exists(path)) return "ERROR: refusing to overwrite an existing file";
    if (content.Length > 100_000) return "ERROR: content too large";
    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
    File.WriteAllText(path, content);
    return "OK: created";
}

static string Replace(string path, string oldText, string newText)
{
    if (!File.Exists(path)) return "ERROR: file not found";
    var content = File.ReadAllText(path);
    var occurrences = content.Split(oldText, StringSplitOptions.None).Length - 1;
    if (string.IsNullOrEmpty(oldText) || occurrences != 1) return "ERROR: old_text must occur exactly once";
    File.WriteAllText(path, content.Replace(oldText, newText, StringComparison.Ordinal));
    return "OK: replaced one fragment";
}
