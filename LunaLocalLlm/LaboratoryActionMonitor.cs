namespace LunaLocalLlm;

public sealed class LaboratoryActionMonitor
{
    string? previousFingerprint;
    int consecutiveRepeats;

    public long TotalActions { get; private set; }

    public string? Observe(string tool,string arguments,string result,bool isError)
    {
        TotalActions++;
        // Polling a running process is expected; only completed failures count.
        if(tool is "process_status" or "process_output" or "process_stdin")return null;
        if(!isError&&tool is not ("read_file" or "read_lines" or "list_files" or "search_text")){previousFingerprint=null;consecutiveRepeats=0;return null;}
        var diagnostic=result.Split('\n').Select(x=>x.Trim())
            .Where(x=>x.Contains("error",StringComparison.OrdinalIgnoreCase)||x.Contains("failed",StringComparison.OrdinalIgnoreCase)||x.Contains("Exception",StringComparison.OrdinalIgnoreCase))
            .TakeLast(3).Select(x=>x.Length>240?x[..240]:x);
        var signature=string.Join("|",diagnostic);
        var fingerprint=$"{tool}\n{(isError&&signature.Length>0?signature:arguments+result)}";
        if(string.Equals(fingerprint,previousFingerprint,StringComparison.Ordinal))consecutiveRepeats++;
        else{previousFingerprint=fingerprint;consecutiveRepeats=1;}
        if(consecutiveRepeats==3||consecutiveRepeats>3&&consecutiveRepeats%10==0)
            return $"repeated identical tool outcome: tool={tool}, failed={isError}, consecutive={consecutiveRepeats}, total_actions={TotalActions}";
        return null;
    }
}
