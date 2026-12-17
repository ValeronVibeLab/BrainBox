using System.Text.RegularExpressions;
namespace LunaLocalLlm;

public sealed class LaboratoryActionMonitor
{
    string? previousFingerprint;
    int consecutiveRepeats;
    readonly Queue<string> recentFailures=new();

    static readonly Regex CausePattern=new(
        @"(?:[\w.]+(?:Error|Exception):[^\r\n]*|(?:No matching distribution found|ModuleNotFoundError|Failed to build|No module named|not found|access is denied|permission denied|msvccompiler)[^\r\n]*)",
        RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    public static string? FailureEvidence(string stderr,bool failed,int? exitCode)
    {
        if(string.IsNullOrWhiteSpace(stderr))return null;
        var matches=CausePattern.Matches(stderr).Select(m=>m.Value.Trim()).Distinct().TakeLast(3).ToArray();
        bool explicitError=Regex.IsMatch(stderr,@"(?im)^\s*(?:error:|fatal error|traceback \(most recent call last\)|[\w.]+(?:Error|Exception):)");
        if(!failed&&exitCode==0&&!explicitError)return null;
        var detail=matches.Length>0?string.Join(" | ",matches):stderr.Trim()[..Math.Min(400,stderr.Trim().Length)];
        if(detail.Length>600)detail=detail[..600];
        return (exitCode==0?"Process returned 0 but stderr reports an error; verify the script's exit handling. ":"")+detail;
    }

    public long TotalActions { get; private set; }
    public int UnproductiveRepeats {get;private set;}

    public string? Observe(string tool,string arguments,string result,bool isError)
    {
        TotalActions++;UnproductiveRepeats=0;
        // Polling a running process is expected; only completed failures count.
        if(tool is "process_status" or "process_output" or "process_stdin")return null;
        string? causeWarning=null;
        if(isError)
        {
            var matches=CausePattern.Matches(result).Select(m=>m.Value.Trim()).ToArray();
            if(matches.Length>0)
            {
                var cause=Regex.Replace(matches[^1],@"\b[A-Z]:\\\S+","<path>",RegexOptions.IgnoreCase).ToLowerInvariant();
                if(cause.Length>240)cause=cause[..240];
                recentFailures.Enqueue(cause);
                while(recentFailures.Count>8)recentFailures.Dequeue();
                UnproductiveRepeats=recentFailures.Count(x=>x==cause);
                if(UnproductiveRepeats==3)
                    causeWarning=$"Repeated failure cause across recent operations: {cause}. Review the cause and change strategy before retrying.";
            }
        }
        else if(tool is not ("read_file" or "read_lines" or "list_files" or "search_text"))recentFailures.Clear();
        if(!isError&&tool is not ("read_file" or "read_lines" or "list_files" or "search_text")){previousFingerprint=null;consecutiveRepeats=0;return causeWarning;}
        var diagnostic=result.Split('\n').Select(x=>x.Trim())
            .Where(x=>x.Contains("error",StringComparison.OrdinalIgnoreCase)||x.Contains("failed",StringComparison.OrdinalIgnoreCase)||x.Contains("Exception",StringComparison.OrdinalIgnoreCase))
            .TakeLast(3).Select(x=>x.Length>240?x[..240]:x);
        var signature=string.Join("|",diagnostic);
        var fingerprint=$"{tool}\n{arguments}\n{(isError&&signature.Length>0?signature:result)}";
        if(string.Equals(fingerprint,previousFingerprint,StringComparison.Ordinal))consecutiveRepeats++;
        else{previousFingerprint=fingerprint;consecutiveRepeats=1;}
        UnproductiveRepeats=Math.Max(UnproductiveRepeats,consecutiveRepeats);
        if(consecutiveRepeats==3||consecutiveRepeats>3&&consecutiveRepeats%10==0)
            return $"The same tool call with identical arguments has failed repeatedly (tool={tool}, consecutive={consecutiveRepeats}, total_actions={TotalActions}). Do not retry unchanged arguments. Inspect the error/output, change the path or strategy, or report the blocker.";
        return causeWarning;
    }
}
