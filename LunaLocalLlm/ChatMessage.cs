namespace LunaLocalLlm; public record ChatMessage(string role,string content) { public Guid Id { get; init; } = Guid.NewGuid(); }
