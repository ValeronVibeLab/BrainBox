namespace LunaLocalLlm;

public static class LaboratoryGenerationBudget
{
    public const int PreferredMaxTokens=32_768;
    const int ContextReserve=1_024;

    public static int Calculate(int contextSize,int serializedRequestCharacters)
    {
        // One character per token is deliberately conservative.  It keeps a
        // development request inside the context even for unusual tokenizers.
        var available=(long)contextSize-ContextReserve-Math.Max(0,serializedRequestCharacters);
        return (int)Math.Clamp(available,1,PreferredMaxTokens);
    }
}
