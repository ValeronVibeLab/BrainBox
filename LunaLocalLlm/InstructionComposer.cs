namespace LunaLocalLlm;

public static class InstructionComposer
{
    public static string Compose(string? commonInstructions,string? chatInstructions)
    {
        var parts=new List<string>();
        if(!string.IsNullOrWhiteSpace(commonInstructions))parts.Add("# Общие инструкции пользователя\n"+commonInstructions.Trim());
        if(!string.IsNullOrWhiteSpace(chatInstructions))parts.Add("# Инструкции текущего чата\n"+chatInstructions.Trim());
        return string.Join("\n\n",parts);
    }
}
