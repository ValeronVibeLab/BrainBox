using System.IO;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace LunaLocalLlm;

public enum AudioCue { Listening, Recognizing, Generating, Speaking }

public sealed class AudioCueService
{
    const int SampleRate=24000;
    const double Volume=0.09;
    readonly SemaphoreSlim gate=new(1,1);
    public string? OutputDeviceId { get; set; }

    public async Task PlayAsync(AudioCue cue,CancellationToken token)
    {
        await gate.WaitAsync(token);
        try
        {
            using var device=AudioDevices.Resolve(DataFlow.Render,OutputDeviceId,out var fallback);
            var mixFormat=device.AudioClient.MixFormat;
            var buffer=new BufferedWaveProvider(mixFormat){ReadFully=true,BufferDuration=TimeSpan.FromSeconds(3),DiscardOnBufferOverflow=false};
            using var output=new WasapiOut(device,AudioClientShareMode.Shared,true,80);
            output.Init(buffer);
            buffer.AddSamples(new byte[Math.Max(1,mixFormat.AverageBytesPerSecond/20)],0,Math.Max(1,mixFormat.AverageBytesPerSecond/20));
            AddToBuffer(buffer,cue);
            output.Play();
            while(buffer.BufferedBytes>0)await Task.Delay(10,token);
            await Task.Delay(35,token);
            output.Stop();
            AudioDiagnostics.Log($"audio cue played: {cue}; device={device.FriendlyName}; fallback={fallback}");
        }
        catch(OperationCanceledException){throw;}
        catch(Exception ex){AudioDiagnostics.Log($"audio cue skipped ({cue}): {ex.Message}");}
        finally{gate.Release();}
    }

    public static void AddToBuffer(BufferedWaveProvider destination,AudioCue cue)
    {
        var pcm=CreatePcm(cue);
        using var source=new RawSourceWaveStream(new MemoryStream(pcm,false),new WaveFormat(SampleRate,16,1));
        using var resampler=new MediaFoundationResampler(source,destination.WaveFormat){ResamplerQuality=60};
        var bytes=new byte[4096];int read;
        while((read=resampler.Read(bytes,0,bytes.Length))>0)destination.AddSamples(bytes,0,read);
    }

    static byte[] CreatePcm(AudioCue cue)
    {
        var notes=cue switch
        {
            AudioCue.Listening => new[]{(520d,70),(660d,95)},
            AudioCue.Recognizing => new[]{(700d,65),(590d,90)},
            AudioCue.Generating => new[]{(440d,75),(550d,105)},
            _ => new[]{(660d,70),(825d,105)}
        };
        const int gapMs=18,leadMs=22,tailMs=28;
        var totalMs=leadMs+tailMs+notes.Sum(note=>note.Item2)+gapMs*(notes.Length-1);
        var result=new byte[totalMs*SampleRate/1000*2];var sampleIndex=leadMs*SampleRate/1000;
        foreach(var (frequency,durationMs) in notes)
        {
            var count=durationMs*SampleRate/1000;
            for(var i=0;i<count;i++)
            {
                var phase=2*Math.PI*frequency*i/SampleRate;
                var envelope=Math.Sin(Math.PI*i/Math.Max(1,count-1));envelope*=envelope;
                var value=(Math.Sin(phase)+0.14*Math.Sin(phase*2))*Volume*envelope;
                var sample=(short)Math.Clamp(value*short.MaxValue,short.MinValue,short.MaxValue);
                var offset=(sampleIndex+i)*2;result[offset]=(byte)sample;result[offset+1]=(byte)(sample>>8);
            }
            sampleIndex+=count+gapMs*SampleRate/1000;
        }
        return result;
    }
}
