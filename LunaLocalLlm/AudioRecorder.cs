using System.IO;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace LunaLocalLlm;

public sealed class AudioRecorder : IDisposable
{
    readonly object gate = new();
    WasapiCapture? input;
    MMDevice? device;
    WaveFileWriter? writer;
    string? targetPath;
    string? rawPath;
    bool disposed;

    public string? DeviceId { get; set; }
    public event Action<float>? Level;

    public void Open()
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (input != null) return;
            device = AudioDevices.Resolve(DataFlow.Capture, DeviceId, out var fallback);
            try
            {
                if(device.AudioEndpointVolume.Mute)
                {
                    device.AudioEndpointVolume.Mute=false;
                    AudioDiagnostics.Log($"capture endpoint was muted and has been unmuted: {device.FriendlyName}");
                }
            }
            catch(Exception ex){AudioDiagnostics.Log($"capture endpoint mute state could not be changed: {ex.Message}");}
            input = new WasapiCapture(device, true, 50);
            input.DataAvailable += OnDataAvailable;
            input.RecordingStopped += OnRecordingStopped;
            input.StartRecording();
            AudioDiagnostics.Log($"capture device opened: {device.FriendlyName}; id={device.ID}; format={input.WaveFormat}; fallback={fallback}");
        }
    }

    public void Start(string path)
    {
        Open();
        lock (gate)
        {
            if (writer != null) throw new InvalidOperationException("Запись уже выполняется.");
            targetPath = path;
            rawPath = Path.Combine(Path.GetTempPath(), $"luna-capture-raw-{Guid.NewGuid():N}.wav");
            writer = new WaveFileWriter(rawPath, input!.WaveFormat);
            AudioDiagnostics.Log($"capture segment started: {Path.GetFileName(path)}");
        }
    }

    public Task StopAsync()
    {
        string? source;
        string? destination;
        lock (gate)
        {
            if (writer == null) return Task.CompletedTask;
            writer.Dispose();
            writer = null;
            source = rawPath;
            destination = targetPath;
            rawPath = null;
            targetPath = null;
        }
        if (source != null && destination != null)
        {
            try
            {
                using var reader = new WaveFileReader(source);
                using var resampler = new MediaFoundationResampler(reader, new WaveFormat(16000, 16, 1)) { ResamplerQuality = 60 };
                WaveFileWriter.CreateWaveFile(destination, resampler);
                AudioDiagnostics.Log("capture segment stopped and converted to 16000 Hz mono PCM16; device remains open");
            }
            finally { TryDelete(source); }
        }
        return Task.CompletedTask;
    }

    public void Close()
    {
        WasapiCapture? capture;
        MMDevice? endpoint;
        lock (gate)
        {
            writer?.Dispose();
            writer = null;
            TryDelete(rawPath);
            rawPath = null;
            targetPath = null;
            capture = input;
            endpoint = device;
            input = null;
            device = null;
        }
        if (capture == null) return;
        try { capture.StopRecording(); } catch { }
        capture.DataAvailable -= OnDataAvailable;
        capture.RecordingStopped -= OnRecordingStopped;
        capture.Dispose();
        endpoint?.Dispose();
        AudioDiagnostics.Log("capture device closed");
    }

    void OnDataAvailable(object? sender, WaveInEventArgs e)
    {
        WaveFormat? format;
        lock (gate) { writer?.Write(e.Buffer, 0, e.BytesRecorded); format = input?.WaveFormat; }
        if (format == null) return;
        Level?.Invoke(CalculateRms(e.Buffer, e.BytesRecorded, format));
    }

    static float CalculateRms(byte[] buffer, int count, WaveFormat format)
    {
        double sum = 0; var samples = 0;
        if (format.Encoding == WaveFormatEncoding.IeeeFloat && format.BitsPerSample == 32)
        {
            for (var i = 0; i + 3 < count; i += 4) { var sample = BitConverter.ToSingle(buffer, i); sum += sample * sample; samples++; }
        }
        else if (format.BitsPerSample == 16)
        {
            for (var i = 0; i + 1 < count; i += 2) { var sample = BitConverter.ToInt16(buffer, i) / 32768.0; sum += sample * sample; samples++; }
        }
        else return 0;
        return (float)Math.Sqrt(sum / Math.Max(1, samples));
    }

    void OnRecordingStopped(object? sender, StoppedEventArgs e)
    {
        if (e.Exception != null) AudioDiagnostics.Log($"capture device error: {e.Exception.Message}");
    }

    static void TryDelete(string? path){if(path==null)return;try{File.Delete(path);}catch{}}

    public void Dispose()
    {
        lock (gate) { if (disposed) return; disposed = true; }
        Close();
    }
}
