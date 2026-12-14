using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace LunaLocalLlm;
public sealed class WhisperService
{
    readonly AudioRecorder recorder=new();
    bool persistentCapture;
    public string? CaptureDeviceId { get=>recorder.DeviceId; set=>recorder.DeviceId=value; }
    public void BeginConversationAudio(){persistentCapture=true;recorder.Open();AudioDiagnostics.Log("conversation capture session started");}
    public void EndConversationAudio(){persistentCapture=false;recorder.Close();AudioDiagnostics.Log("conversation capture session ended");}
    public string StartRecording(){var path=Path.Combine(Path.GetTempPath(),$"luna-whisper-{Guid.NewGuid():N}.wav");recorder.Start(path);return path;}
    public async Task<string?> RecordUntilSilenceAsync(TimeSpan silence,TimeSpan maximum,CancellationToken token,Action<string>? status=null)
    {
        var path=Path.Combine(Path.GetTempPath(),$"luna-whisper-{Guid.NewGuid():N}.wav");var detector=new VoiceActivityDetector(silence);var stop= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);var maximumLevel=0f;
        void Level(float value){maximumLevel=Math.Max(maximumLevel,value);var now=DateTime.UtcNow;if(detector.Feed(value,now)){stop.TrySetResult();return;}if(detector.HasSpeech)status?.Invoke("Вы говорите");}
        recorder.Level+=Level;try{recorder.Start(path);status?.Invoke("Слушаю");using(token.Register(()=>stop.TrySetCanceled(token))){await Task.WhenAny(stop.Task,Task.Delay(maximum,token));}token.ThrowIfCancellationRequested();await recorder.StopAsync();AudioDiagnostics.Log($"capture segment VAD result: speech={detector.HasSpeech}; meaningful={detector.HasMeaningfulSpeech}; speech-ms={detector.SpeechDuration.TotalMilliseconds:F0}; peak-rms={maximumLevel:F5}");if(!detector.HasMeaningfulSpeech){TryDelete(path);return null;}return path;}catch{try{await recorder.StopAsync();}catch{}TryDelete(path);throw;}finally{recorder.Level-=Level;}
    }
    public async Task<string> StopAndTranscribeAsync(string wav,CancellationToken token)
    {
        await recorder.StopAsync();if(!persistentCapture)recorder.Close();
        var root=Path.Combine(AppContext.BaseDirectory,"WhisperRuntime");var exe=Path.Combine(root,"Release","whisper-cli.exe");var model=Path.Combine(root,"ggml-base.bin");
        try
        {
            await Task.Delay(100,token);if(!File.Exists(exe)||!File.Exists(model))throw new FileNotFoundException("Whisper runtime или модель не найдены.");
            var psi=new ProcessStartInfo(exe){WorkingDirectory=root,UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8};
            foreach(var argument in new[]{"-m",model,"-f",wav,"-l","ru","-nt","-np","-sns","-nth","0.45","-lpt","-0.80","-et","2.20"})psi.ArgumentList.Add(argument);
            using var process=Process.Start(psi)??throw new InvalidOperationException("Не удалось запустить Whisper.");
            var output=await ReadProcessOutputAsync(process,token);
            if(process.ExitCode!=0)throw new InvalidOperationException("Whisper завершился с ошибкой.");
            var text=SpeechTranscriptFilter.Normalize(output.Split(['\r','\n'],StringSplitOptions.RemoveEmptyEntries));
            if(text.Length==0)AudioDiagnostics.Log("Whisper result rejected as empty or non-speech annotation");else AudioDiagnostics.Log($"Whisper result accepted: characters={text.Length}; words={text.Split(' ',StringSplitOptions.RemoveEmptyEntries).Length}");
            return text;
        }
        finally{TryDelete(wav);}
    }
    internal static async Task<string> ReadProcessOutputAsync(Process process,CancellationToken token)
    {
        var standardOutput=process.StandardOutput.ReadToEndAsync();var standardError=process.StandardError.ReadToEndAsync();
        using var cancellation=token.Register(static state=>{var child=(Process)state!;try{if(!child.HasExited)child.Kill(true);}catch{ }},process);
        try{await process.WaitForExitAsync(token);}
        catch(OperationCanceledException)
        {
            try{if(!process.HasExited)process.Kill(true);}catch{ }
            try{await process.WaitForExitAsync(CancellationToken.None);}catch{ }
            try{await Task.WhenAll(standardOutput,standardError);}catch{ }
            throw;
        }
        var output=await standardOutput;await standardError;return output;
    }
    public void Cancel(){persistentCapture=false;recorder.Close();}
    static void TryDelete(string path){try{File.Delete(path);}catch{}}
}
