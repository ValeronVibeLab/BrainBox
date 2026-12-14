namespace LunaLocalLlm;

public sealed class VoiceActivityDetector
{
    readonly TimeSpan calibration = TimeSpan.FromMilliseconds(600); readonly TimeSpan silence;
    static readonly TimeSpan speechConfirmation=TimeSpan.FromMilliseconds(250);
    static readonly TimeSpan minimumSpeech=TimeSpan.FromMilliseconds(400);
    static readonly TimeSpan candidateGap=TimeSpan.FromMilliseconds(70);
    DateTime started; DateTime lastSpeech; DateTime? candidateStarted; DateTime candidateLastActive; double noiseFloor=0.003; bool calibrated; TimeSpan speechDuration;
    public bool HasSpeech { get; private set; }
    public bool HasMeaningfulSpeech => HasSpeech&&speechDuration>=minimumSpeech;
    public TimeSpan SpeechDuration => speechDuration;
    public VoiceActivityDetector(TimeSpan silence){this.silence=silence;started=DateTime.UtcNow;lastSpeech=started;}
    public bool Feed(float level,DateTime now)
    {
        if(!calibrated&&now-started<calibration){noiseFloor=noiseFloor*.9+Math.Max(0,level)*.1;return false;}
        calibrated=true;var threshold=Math.Max(0.008,noiseFloor*3.0);
        if(level>=threshold)
        {
            if(HasSpeech)
            {
                if(now-candidateLastActive<=candidateGap)speechDuration+=now-candidateLastActive;
                candidateLastActive=now;lastSpeech=now;return false;
            }
            if(candidateStarted==null||now-candidateLastActive>candidateGap)candidateStarted=now;
            candidateLastActive=now;
            if(now-candidateStarted.Value>=speechConfirmation){HasSpeech=true;speechDuration=now-candidateStarted.Value;lastSpeech=now;}
            return false;
        }
        if(!HasSpeech&&candidateStarted!=null&&now-candidateLastActive>candidateGap)candidateStarted=null;
        if(!HasSpeech)noiseFloor=noiseFloor*.98+Math.Max(0,level)*.02;
        return HasSpeech&&now-lastSpeech>=silence;
    }
    public TimeSpan SilenceDuration(DateTime now)=>HasSpeech?now-lastSpeech:TimeSpan.Zero;
}
