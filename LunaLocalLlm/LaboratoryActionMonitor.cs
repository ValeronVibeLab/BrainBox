namespace LunaLocalLlm;

public sealed class LaboratoryActionMonitor
{
    string? previousFingerprint;
    int consecutiveRepeats;

    public long TotalActions { get; private set; }

    public string? Observe(string tool,string arguments,string result,bool isError)
    {
        TotalActions++;
        var fingerprint=$"{tool}\n{arguments}\n{isError}\n{result}";
        if(string.Equals(fingerprint,previousFingerprint,StringComparison.Ordinal))consecutiveRepeats++;
        else{previousFingerprint=fingerprint;consecutiveRepeats=1;}
        if(consecutiveRepeats==3||consecutiveRepeats>3&&consecutiveRepeats%10==0)
            return $"repeated identical tool result: tool={tool}, consecutive={consecutiveRepeats}, total_actions={TotalActions}";
        return null;
    }
}
