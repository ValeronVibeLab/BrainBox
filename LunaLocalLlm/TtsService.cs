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
    readonly Queue<string> pending = new();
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
    public bool IsPlaybackActive { get { lock(playbackGate)return playbackActive; } }
    public bool SpeechWasPlayed => Volatile.Read(ref speechPlayed)!=0;

    public bool IsReady => process is { HasExited: false };

    public async Task StartAsync(CancellationToken token)
    {
        if (IsReady) return;
        var root=Path.Combine(AppContext.BaseDirectory,"TtsRuntime"); var python=Path.Combine(root,"runtime","python.exe"); var server=Path.Combine(root,"server.py"); var model=Path.Combine(root,"models","v5_5_ru.pt");
        if(!File.Exists(python)||!File.Exists(server)||!File.Exists(model)) throw new FileNotFoundException("Локальный Silero TTS не найден.");
        var log=Path.Combine(Path.GetTempPath(),"luna-silero-tts.log"); var args=$"\"{server}\" --host 127.0.0.1 --port 8794 --model \"{model}\" --settings \"{Path.Combine(root,"settings.json")}\" --log \"{log}\"";
        process=Process.Start(new ProcessStartInfo(python,args){WorkingDirectory=root,UseShellExecute=false,CreateNoWindow=true})??throw new InvalidOperationException("Не удалось запустить Silero TTS.");
        http.BaseAddress=new Uri("http://127.0.0.1:8794"); for(var i=0;i<80;i++){token.ThrowIfCancellationRequested();try{if((await http.GetAsync("/health",token)).IsSuccessStatusCode)return;}catch{}await Task.Delay(250,token);}throw new TimeoutException("Silero TTS не подтвердил готовность.");
    }

    public async Task SpeakAsync(IEnumerable<string> sentences,CancellationToken token)
    {
        lock(gate){foreach(var s in sentences.Select(value=>PrepareForSpeech(value,CleanResponseText)).Where(x=>!string.IsNullOrWhiteSpace(x)))pending.Enqueue(s);}
        try
        {
            while(true){token.ThrowIfCancellationRequested();string? sentence;lock(gate){sentence=pending.Count>0?pending.Dequeue():null;}if(sentence==null)return;var bytes=await SynthesizeAsync(sentence,token);var file=Path.Combine(Path.GetTempPath(),$"luna-tts-{Guid.NewGuid():N}.wav");await File.WriteAllBytesAsync(file,bytes,token);await PlayAsync(file,token);TryDelete(file);}
        }
        finally { CloseOutput(); }
    }

    public void BeginSpeech(CancellationToken token)
    {
        Stop();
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
                    try
                    {
                        var bytes=await SynthesizeAsync(s,localCancel.Token); var file=Path.Combine(Path.GetTempPath(),$"luna-tts-{Guid.NewGuid():N}.wav");
                        await File.WriteAllBytesAsync(file,bytes,localCancel.Token); await PlayAsync(file,localCancel.Token); TryDelete(file);
                    }
                    catch(OperationCanceledException){throw;}
                    catch(Exception ex){AudioDiagnostics.Log($"TTS fragment failed: {ex.Message}");File.AppendAllText(Path.Combine(Path.GetTempPath(),"luna-silero-client.log"),$"{DateTime.UtcNow:O} TTS fragment failed: {ex.Message}{Environment.NewLine}");}
                }
            }
            catch(OperationCanceledException){}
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

    public void EnqueueSentence(string sentence){var prepared=PrepareForSpeech(sentence,CleanResponseText);if(string.IsNullOrWhiteSpace(prepared))return;Channel<string>? target;lock(gate)target=channel;target?.Writer.TryWrite(prepared);}

    public void CompleteSpeech(){Channel<string>? target;lock(gate){target=channel;channel=null;}target?.Writer.TryComplete();}

    public async Task FinishSpeechAsync()
    {
        CompleteSpeech();Task? current;lock(gate)current=worker;if(current!=null)try{await current;}catch(OperationCanceledException){}
    }

    public async Task<IReadOnlyList<string>> GetAvailableVoicesAsync(CancellationToken token)
    {
        await StartAsync(token);
        using var response=await http.GetAsync("/v1/voices",token);
        if(!response.IsSuccessStatusCode) throw new HttpRequestException($"Silero TTS {(int)response.StatusCode}: не удалось получить список голосов.");
        using var document=JsonDocument.Parse(await response.Content.ReadAsStreamAsync(token));
        return document.RootElement.GetProperty("voices").EnumerateArray()
            .Select(value=>value.GetString()).Where(value=>!string.IsNullOrWhiteSpace(value))
            .Select(value=>value!).ToArray();
    }

    async Task<byte[]> SynthesizeAsync(string text,CancellationToken token){var voice=Preferences.Voice;var speed=Preferences.Speed;var pitch=Preferences.Pitch;using var body=new StringContent(JsonSerializer.Serialize(new{text,voice,speed,pitch}),Encoding.UTF8,"application/json");using var r=await http.PostAsync("/v1/synthesize",body,token);if(!r.IsSuccessStatusCode){var details=await r.Content.ReadAsStringAsync(token);throw new HttpRequestException($"Silero TTS {(int)r.StatusCode}: {details}");}return await r.Content.ReadAsByteArrayAsync(token);}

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

    async Task PlayAsync(string file,CancellationToken token)
    {
        using var reader = new WaveFileReader(file);
        BufferedWaveProvider buffer;
        var startedPlayback=false;
        lock (playbackGate)
        {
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
        while ((read = resampler.Read(bytes, 0, bytes.Length)) > 0) buffer.AddSamples(bytes, 0, read);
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
        lock(gate){pending.Clear();cancel=speechCancel;speechCancel=null;current=channel;channel=null;worker=null;}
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
