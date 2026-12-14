using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Channels;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace LunaLocalLlm;

public sealed class TtsService : IAsyncDisposable
{
    readonly HttpClient http = new();
    readonly object gate = new();
    readonly object playbackGate = new();
    readonly SemaphoreSlim startupGate = new(1,1);
    readonly string runtimeDirectory;
    Exception? speechError;
    Uri? endpoint;
    Process? process;
    Channel<string>? channel;
    Task? worker;
    CancellationTokenSource? speechCancel;
    long speechVersion;
    WasapiOut? output;
    MMDevice? outputDevice;
    BufferedWaveProvider? playbackBuffer;
    bool playbackActive;
    int speechPlayed;
    public string? OutputDeviceId { get; set; }
    public bool ResponseCueEnabled { get; set; }
    public bool CleanResponseText { get; set; } = true;
    public TtsPreferences Preferences { get; }=TtsPreferences.Load();
    public event EventHandler<bool>? PlaybackStateChanged;
    public event EventHandler<string>? SpeechFailed;
    public TtsService(string? runtimeDirectory=null)=>this.runtimeDirectory=runtimeDirectory??AppContext.BaseDirectory;
    public bool IsPlaybackActive { get { lock(playbackGate)return playbackActive; } }
    public bool SpeechWasPlayed => Volatile.Read(ref speechPlayed)!=0;

    public bool IsReady => endpoint!=null && process is { HasExited: false };

    public async Task StartAsync(CancellationToken token)
    {
        await startupGate.WaitAsync(token);
        try
        {
            if(IsReady)return;
            var root=Path.Combine(runtimeDirectory,"VoiceRuntime");
            var python=Path.Combine(root,"runtime","python.exe");var server=Path.Combine(root,"server.py");var model=Path.Combine(root,"models","lira-v4-70000.onnx");
            if(!File.Exists(python)||!File.Exists(server)||!File.Exists(model)||!File.Exists(model+".json"))throw new FileNotFoundException(AppText.Pick("Комплект озвучки Лиры не найден. Текстовый чат остаётся доступен.","Lira voice runtime is missing. Text chat remains available."));
            var launchRoot=WindowsShortPath.PreferShortPath(root);
            if(Path.Combine(launchRoot,"runtime","Lib","site-packages","onnxruntime","capi","onnxruntime_pybind11_state.pyd").Length>=240)
                throw new InvalidOperationException(AppText.Pick("Путь к распакованной BrainBox слишком длинный для запуска голосового модуля Windows. Переместите папку программы ближе к корню диска, например C:\\BrainBox.","The extracted BrainBox folder path is too long for the Windows voice runtime. Move the program closer to the drive root, for example C:\\BrainBox."));
            python=Path.Combine(launchRoot,"runtime","python.exe");server=Path.Combine(launchRoot,"server.py");model=Path.Combine(launchRoot,"models","lira-v4-70000.onnx");
            process?.Dispose();endpoint=null;
            var session=Guid.NewGuid().ToString("N");
            var start=new ProcessStartInfo(python){WorkingDirectory=launchRoot,UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
            foreach(var value in new[]{"-I","-B",server,"--model",model,"--config",model+".json","--port","0","--session",session})start.ArgumentList.Add(value);
            process=Process.Start(start)??throw new InvalidOperationException("Failed to start Lira Piper.");
            var errors=process.StandardError.ReadToEndAsync();
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);timeout.CancelAfter(TimeSpan.FromSeconds(45));
            try
            {
                var line=await process.StandardOutput.ReadLineAsync(timeout.Token)??throw new InvalidOperationException("Lira exited before readiness: "+(await errors));
                using var ready=JsonDocument.Parse(line);
                if(!ready.RootElement.GetProperty("ready").GetBoolean()||ready.RootElement.GetProperty("session").GetString()!=session)throw new InvalidOperationException("Invalid Lira readiness response.");
                endpoint=new Uri($"http://127.0.0.1:{ready.RootElement.GetProperty("port").GetInt32()}");
                using var health=await http.GetAsync(new Uri(endpoint,"/health"),timeout.Token);health.EnsureSuccessStatusCode();
                using var info=JsonDocument.Parse(await health.Content.ReadAsStringAsync(timeout.Token));
                if(!info.RootElement.GetProperty("model_loaded").GetBoolean()||info.RootElement.GetProperty("session").GetString()!=session)throw new InvalidOperationException("Lira model is not ready.");
                _=process.StandardOutput.ReadToEndAsync();
            }
            catch
            {
                endpoint=null;try{if(!process.HasExited)process.Kill(true);await process.WaitForExitAsync();}catch{}process.Dispose();process=null;throw;
            }
        }
        finally{startupGate.Release();}
    }

    public async Task SpeakAsync(IEnumerable<string> sentences,CancellationToken token)
    {
        await StartAsync(token);BeginSpeech(token);
        foreach(var sentence in sentences)EnqueueSentence(sentence);
        await FinishSpeechAsync();
    }

    public void BeginSpeech(CancellationToken token)
    {
        Stop();
        speechError=null;
        Interlocked.Exchange(ref speechPlayed,0);
        var version=Interlocked.Increment(ref speechVersion);
        var localCancel=CancellationTokenSource.CreateLinkedTokenSource(token);
        var localChannel=Channel.CreateUnbounded<string>();
        lock(gate){speechCancel=localCancel;channel=localChannel;}
        var localWorker=Task.Run(async() =>
        {
            try
            {
                await foreach(var s in localChannel.Reader.ReadAllAsync(localCancel.Token))
                {
                    var file=Path.Combine(Path.GetTempPath(),$"luna-tts-{Guid.NewGuid():N}.wav");
                    try
                    {
                        var bytes=await SynthesizeAsync(s,localCancel.Token);
                        localCancel.Token.ThrowIfCancellationRequested();
                        await File.WriteAllBytesAsync(file,bytes,localCancel.Token); await PlayAsync(file,localCancel.Token,version);
                    }
                    catch(OperationCanceledException){throw;}
                    catch(Exception ex){AudioDiagnostics.Log($"Lira TTS fragment failed: {ex.Message}");throw;}
                    finally{TryDelete(file);}
                }
            }
            catch(OperationCanceledException){}
            catch(Exception error){if(version==Volatile.Read(ref speechVersion)){speechError=error;SpeechFailed?.Invoke(this,error.Message);}}
            finally
            {
                if(version==Volatile.Read(ref speechVersion))
                {
                    try{await Task.Delay(180,localCancel.Token);}catch(OperationCanceledException){}
                    if(version==Volatile.Read(ref speechVersion))CloseOutput();
                    lock(gate){if(ReferenceEquals(speechCancel,localCancel))speechCancel=null;if(ReferenceEquals(channel,localChannel))channel=null;}
                }
                localCancel.Dispose();
            }
        });
        lock(gate){worker=localWorker;}
    }

    public void EnqueueSentence(string sentence){var prepared=PrepareForSpeech(sentence,CleanResponseText);if(string.IsNullOrWhiteSpace(prepared))return;Channel<string>? target;lock(gate)target=channel;foreach(var part in SplitSpeechText(prepared))target?.Writer.TryWrite(part);}

    internal static IEnumerable<string> SplitSpeechText(string text)
    {
        while(text.Length>450){var cut=text.LastIndexOf(' ',450);if(cut<150)cut=450;if(char.IsHighSurrogate(text[cut-1]))cut--;yield return text[..cut].Trim();text=text[cut..].TrimStart();}
        if(text.Length>0)yield return text;
    }

    public void CompleteSpeech(){Channel<string>? target;lock(gate){target=channel;channel=null;}target?.Writer.TryComplete();}

    public async Task FinishSpeechAsync()
    {
        CompleteSpeech();Task? current;lock(gate)current=worker;if(current!=null)try{await current;}catch(OperationCanceledException){}
        if(speechError!=null)throw new InvalidOperationException("Lira playback failed.",speechError);
    }

    public async Task<IReadOnlyList<string>> GetAvailableVoicesAsync(CancellationToken token)
    {
        await StartAsync(token);
        using var response=await http.GetAsync(new Uri(endpoint!,"/v1/voices"),token);
        if(!response.IsSuccessStatusCode) throw new HttpRequestException($"Lira TTS {(int)response.StatusCode}: failed to get voice.");
        using var document=JsonDocument.Parse(await response.Content.ReadAsStreamAsync(token));
        return document.RootElement.GetProperty("voices").EnumerateArray()
            .Select(value=>value.GetString()).Where(value=>!string.IsNullOrWhiteSpace(value))
            .Select(value=>value!).ToArray();
    }

    async Task<byte[]> SynthesizeAsync(string text,CancellationToken token){await StartAsync(token);var voice="lira";var speed=Preferences.Speed;using var body=new StringContent(JsonSerializer.Serialize(new{text,voice,speed}),Encoding.UTF8,"application/json");using var r=await http.PostAsync(new Uri(endpoint!,"/v1/synthesize"),body,token);if(!r.IsSuccessStatusCode)throw new HttpRequestException($"Lira TTS {(int)r.StatusCode}: synthesis failed.");return await r.Content.ReadAsByteArrayAsync(token);}

    internal static string PrepareForSpeech(string text,bool cleanResponseText=true)
    {
        if(string.IsNullOrWhiteSpace(text))return string.Empty;
        text=ResponseTextNormalizer.ForSpeech(text,cleanResponseText);
        text=Regex.Replace(text,@"https?://\S+|www\.\S+"," ссылка ",RegexOptions.IgnoreCase);
        text=Regex.Replace(text,@"[A-Za-z]+",match=>LatinWordToRussian(match.Value));
        return Regex.Replace(text,@"\s+"," ").Trim();
    }

    static string LatinWordToRussian(string word)
    {
        var known=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase)
        {
            ["LLM"]="эл эл эм",["AI"]="эй ай",["API"]="эй пи ай",["CPU"]="си пи ю",["GPU"]="джи пи ю",["RAM"]="рэм",["HTTP"]="эйч ти ти пи",["HTTPS"]="эйч ти ти пи эс",["USB"]="ю эс би",["Bluetooth"]="блютус",["Windows"]="виндоус",["Whisper"]="виспер",["Silero"]="силеро",["Gemma"]="гемма",["Qwen"]="квен"
        };
        if(known.TryGetValue(word,out var value))return value;
        if(word.Length<=8&&word.All(char.IsUpper))
        {
            var names=new Dictionary<char,string>{{'A',"эй"},{'B',"би"},{'C',"си"},{'D',"ди"},{'E',"и"},{'F',"эф"},{'G',"джи"},{'H',"эйч"},{'I',"ай"},{'J',"джей"},{'K',"кей"},{'L',"эл"},{'M',"эм"},{'N',"эн"},{'O',"оу"},{'P',"пи"},{'Q',"кью"},{'R',"ар"},{'S',"эс"},{'T',"ти"},{'U',"ю"},{'V',"ви"},{'W',"дабл ю"},{'X',"экс"},{'Y',"уай"},{'Z',"зед"}};
            return string.Join(' ',word.Select(c=>names[c]));
        }
        var map=new Dictionary<char,string>{{'a',"а"},{'b',"б"},{'c',"к"},{'d',"д"},{'e',"е"},{'f',"ф"},{'g',"г"},{'h',"х"},{'i',"и"},{'j',"дж"},{'k',"к"},{'l',"л"},{'m',"м"},{'n',"н"},{'o',"о"},{'p',"п"},{'q',"к"},{'r',"р"},{'s',"с"},{'t',"т"},{'u',"у"},{'v',"в"},{'w',"в"},{'x',"кс"},{'y',"й"},{'z',"з"}};
        var result=new StringBuilder();foreach(var c in word.ToLowerInvariant())result.Append(map[c]);return result.ToString();
    }

    async Task PlayAsync(string file,CancellationToken token,long version)
    {
        using var reader = new WaveFileReader(file);
        BufferedWaveProvider buffer;
        var startedPlayback=false;
        lock (playbackGate)
        {
            token.ThrowIfCancellationRequested();if(version!=Volatile.Read(ref speechVersion))throw new OperationCanceledException(token);
            if (output == null)
            {
                outputDevice = AudioDevices.Resolve(DataFlow.Render, OutputDeviceId, out var fallback);
                var mixFormat=outputDevice.AudioClient.MixFormat;
                playbackBuffer = new BufferedWaveProvider(mixFormat) { ReadFully = true, BufferDuration = TimeSpan.FromMinutes(2), DiscardOnBufferOverflow = false };
                output = new WasapiOut(outputDevice, AudioClientShareMode.Shared, true, 120);
                output.Init(playbackBuffer);
                var preRoll = new byte[mixFormat.AverageBytesPerSecond / 4];
                playbackBuffer.AddSamples(preRoll, 0, preRoll.Length);
                if(ResponseCueEnabled)AudioCueService.AddToBuffer(playbackBuffer,AudioCue.Speaking);
                output.Play();
                playbackActive=true;
                startedPlayback=true;
                AudioDiagnostics.Log($"playback device opened: {outputDevice.FriendlyName}; id={outputDevice.ID}; mix format={mixFormat}; fallback={fallback}; 250 ms activation pre-roll");
            }
            buffer = playbackBuffer!;
        }
        if(startedPlayback){Interlocked.Exchange(ref speechPlayed,1);PlaybackStateChanged?.Invoke(this,true);}

        AudioDiagnostics.Log($"playback fragment queued: {Path.GetFileName(file)}, {reader.TotalTime.TotalMilliseconds:F0} ms");
        using var resampler=new MediaFoundationResampler(reader,buffer.WaveFormat){ResamplerQuality=60};
        var bytes = new byte[16384];
        int read;
        while ((read = resampler.Read(bytes, 0, bytes.Length)) > 0)
        {
            token.ThrowIfCancellationRequested();
            while(buffer.BufferLength-buffer.BufferedBytes<read)await Task.Delay(10,token);
            lock(playbackGate){token.ThrowIfCancellationRequested();if(version!=Volatile.Read(ref speechVersion))throw new OperationCanceledException(token);buffer.AddSamples(bytes,0,read);}
        }
        while (buffer.BufferedBytes > 0) await Task.Delay(10, token);
        var pause=Preferences.PauseMilliseconds;
        if(pause>0){var silence=new byte[Math.Max(1,buffer.WaveFormat.AverageBytesPerSecond*pause/1000)];buffer.AddSamples(silence,0,silence.Length);while(buffer.BufferedBytes>0)await Task.Delay(10,token);}
        AudioDiagnostics.Log("playback fragment completed; output remains active");
    }

    public void Stop()
    {
        Interlocked.Increment(ref speechVersion);
        Interlocked.Exchange(ref speechPlayed,0);
        CancellationTokenSource? cancel;Channel<string>? current;
        lock(gate){cancel=speechCancel;speechCancel=null;current=channel;channel=null;worker=null;}
        try{cancel?.Cancel();}catch(ObjectDisposedException){}
        current?.Writer.TryComplete();
        CloseOutput();
    }

    void CloseOutput()
    {
        var stoppedPlayback=false;
        lock (playbackGate)
        {
            if (output == null) return;
            try { output.Stop(); } catch { }
            output.Dispose();
            output = null;
            outputDevice?.Dispose();
            outputDevice = null;
            playbackBuffer = null;
            stoppedPlayback=playbackActive;
            playbackActive=false;
            AudioDiagnostics.Log("playback device closed");
        }
        if(stoppedPlayback)PlaybackStateChanged?.Invoke(this,false);
    }

    static void TryDelete(string file){try{File.Delete(file);}catch{}}

    public async ValueTask DisposeAsync(){Stop();if(process is { HasExited:false }){try{process.Kill(true);await process.WaitForExitAsync();}catch{}}process?.Dispose();http.Dispose();}
}
