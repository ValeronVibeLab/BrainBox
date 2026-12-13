using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace LunaLocalLlm;

public sealed record ContextPlan(int ContextSize,int ModelMaximum,long ModelMiB,long ContextMiB,long ComputeMiB,long ConservativeMiB,long RequiredMiB,long BudgetMiB,long AvailableMiB)
{
    public double RequiredGiB=>RequiredMiB/1024d;
    public double BudgetGiB=>BudgetMiB/1024d;
}

public static partial class ContextPlanner
{
    public const long AbsoluteBudgetMiB=48*1024;
    public const long WindowsReserveMiB=16*1024;
    public const long FixedSafetyMiB=1024;
    public const double SafetyFactor=1.15;
    const int Alignment=256;

    public static async Task<ContextPlan> CreateAsync(string modelPath,ModelProfile profile,string runtimeDirectory,CancellationToken token=default)
    {
        var maximum=ReadModelContext(modelPath);
        var minimum=AlignUp(Math.Max(4096,profile.MaxTokens+257));
        if(maximum<minimum)throw new InvalidOperationException(AppText.Pick($"Предел модели ({maximum:N0}) меньше минимального контекста, необходимого для ответа ({minimum:N0}).",$"Model limit ({maximum:N0}) is smaller than the minimum context required for a response ({minimum:N0})."));
        var budget=GetBudget();
        if(budget.BudgetMiB<=0)throw new InvalidOperationException(AppText.Pick($"Недостаточно свободной RAM: доступно {budget.AvailableMiB/1024d:0.0} ГБ, требуется сохранить резерв 16 ГБ.",$"Insufficient free RAM: {budget.AvailableMiB/1024d:0.0} GB available, 16 GB reserve required."));
        if(!profile.AutomaticContext)return await EstimateCheckedAsync(modelPath,profile,profile.ContextSize,maximum,budget,runtimeDirectory,token);
        var maxPlan=await EstimateCheckedAsync(modelPath,profile,maximum,maximum,budget,runtimeDirectory,token,false);
        if(maxPlan.RequiredMiB<=budget.BudgetMiB)return maxPlan;
        var minPlan=await EstimateCheckedAsync(modelPath,profile,minimum,maximum,budget,runtimeDirectory,token,false);
        if(minPlan.RequiredMiB>budget.BudgetMiB)throw new InvalidOperationException(AppText.Pick($"Модель не помещается в безопасный бюджет даже при контексте {minimum:N0}: требуется {minPlan.RequiredGiB:0.0} ГБ, доступный бюджет {minPlan.BudgetGiB:0.0} ГБ.",$"Model does not fit in the safe memory budget even at {minimum:N0} context: {minPlan.RequiredGiB:0.0} GB required, {minPlan.BudgetGiB:0.0} GB budget available."));
        var low=minimum/Alignment;var high=maximum/Alignment;var best=minPlan;
        while(low<=high)
        {
            var middle=(low+high)/2;var candidate=middle*Alignment;
            if(candidate<=minimum){low=middle+1;continue;}
            var plan=await EstimateCheckedAsync(modelPath,profile,candidate,maximum,budget,runtimeDirectory,token,false);
            if(plan.RequiredMiB<=budget.BudgetMiB){best=plan;low=middle+1;}else high=middle-1;
        }
        var current=GetBudget();
        if(best.RequiredMiB>current.BudgetMiB)throw new InvalidOperationException(AppText.Pick($"Доступная память изменилась во время расчёта. Теперь требуется {best.RequiredGiB:0.0} ГБ при бюджете {current.BudgetMiB/1024d:0.0} ГБ. Повторите загрузку.",$"Available memory changed during calculation. Now {best.RequiredGiB:0.0} GB is required with {current.BudgetMiB/1024d:0.0} GB budget. Retry loading."));
        return best with{BudgetMiB=current.BudgetMiB,AvailableMiB=current.AvailableMiB};
    }

    static async Task<ContextPlan> EstimateCheckedAsync(string modelPath,ModelProfile profile,int context,int maximum,(long AvailableMiB,long BudgetMiB) budget,string runtimeDirectory,CancellationToken token,bool enforce=true)
    {
        if(context<512||context>maximum)throw new InvalidOperationException(AppText.Pick($"Контекст {context:N0} превышает предел GGUF {maximum:N0} или меньше допустимого минимума.",$"Context {context:N0} exceeds the GGUF limit {maximum:N0} or is below the minimum."));
        var estimate=await RunEstimatorAsync(modelPath,profile,context,runtimeDirectory,token);
        var fileMiB=(long)Math.Ceiling(new FileInfo(modelPath).Length/1048576d);
        var conservative=Math.Max(estimate.ModelMiB,fileMiB)+estimate.ContextMiB+estimate.ComputeMiB;
        var required=(long)Math.Ceiling(conservative*SafetyFactor)+FixedSafetyMiB;
        var plan=new ContextPlan(context,maximum,estimate.ModelMiB,estimate.ContextMiB,estimate.ComputeMiB,conservative,required,budget.BudgetMiB,budget.AvailableMiB);
        if(enforce&&required>budget.BudgetMiB)throw new InvalidOperationException(AppText.Pick($"Контекст {context:N0} небезопасен при текущем объёме RAM: требуется около {plan.RequiredGiB:0.0} ГБ, доступный бюджет {plan.BudgetGiB:0.0} ГБ.",$"Context {context:N0} is unsafe for current RAM: ~{plan.RequiredGiB:0.0} GB required, {plan.BudgetGiB:0.0} GB budget available."));
        return plan;
    }

    static async Task<(long ModelMiB,long ContextMiB,long ComputeMiB)> RunEstimatorAsync(string modelPath,ModelProfile profile,int context,string runtimeDirectory,CancellationToken token)
    {
        var exe=Path.Combine(runtimeDirectory,"llama-fit-params.exe");
        if(!File.Exists(exe))throw new FileNotFoundException(AppText.Pick("Не найден llama-fit-params.exe. Автоматический расчёт контекста недоступен.","llama-fit-params.exe not found. Automatic context calculation is unavailable."),exe);
        var start=new ProcessStartInfo(exe){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8};
        void Arg(string value)=>start.ArgumentList.Add(value);
        Arg("--model");Arg(modelPath);Arg("--ctx-size");Arg(context.ToString(CultureInfo.InvariantCulture));Arg("--batch-size");Arg(profile.BatchSize.ToString(CultureInfo.InvariantCulture));Arg("--ubatch-size");Arg(profile.MicroBatchSize.ToString(CultureInfo.InvariantCulture));Arg("--fit-print");Arg("on");Arg("--log-colors");Arg("off");
        if(profile.LoadMode!="auto"){Arg("--load-mode");Arg(profile.LoadMode);}
        using var process=Process.Start(start)??throw new InvalidOperationException(AppText.Pick("Не удалось запустить llama-fit-params.exe.","Failed to start llama-fit-params.exe."));
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);timeout.CancelAfter(TimeSpan.FromSeconds(30));
        var stdout=process.StandardOutput.ReadToEndAsync(timeout.Token);var stderr=process.StandardError.ReadToEndAsync(timeout.Token);
        try{await process.WaitForExitAsync(timeout.Token);}catch(OperationCanceledException){try{process.Kill(true);}catch{}throw new TimeoutException(AppText.Pick("Расчёт контекста не завершился за 30 секунд.","Context calculation did not finish within 30 seconds."));}
        var output=await stdout;var diagnostics=await stderr;
        if(process.ExitCode!=0){AudioDiagnostics.Log($"context estimator failed ({process.ExitCode}): {diagnostics}");throw new InvalidOperationException(AppText.Pick($"Оценщик памяти завершился с ошибкой ({process.ExitCode}). Подробности записаны в журнал.",$"Memory estimator exited with error ({process.ExitCode}). Details were written to the log."));}
        var match=HostMemoryLine().Match(output);
        if(!match.Success){AudioDiagnostics.Log($"unexpected context estimator output: stdout={output}; stderr={diagnostics}");throw new InvalidOperationException(AppText.Pick("Не удалось распознать результат llama-fit-params.exe. Формат вывода не соответствует установленной версии.","Failed to parse llama-fit-params.exe output. Output format does not match the installed version."));}
        return(long.Parse(match.Groups[1].Value,CultureInfo.InvariantCulture),long.Parse(match.Groups[2].Value,CultureInfo.InvariantCulture),long.Parse(match.Groups[3].Value,CultureInfo.InvariantCulture));
    }

    public static int ReadModelContext(string path)
    {
        using var stream=File.OpenRead(path);using var reader=new BinaryReader(stream,Encoding.UTF8,false);
        if(Encoding.ASCII.GetString(reader.ReadBytes(4))!="GGUF")throw new InvalidDataException(AppText.Pick("Файл не содержит корректный заголовок GGUF.","File does not contain a valid GGUF header."));
        _=reader.ReadUInt32();_=reader.ReadUInt64();var count=reader.ReadUInt64();string? architecture=null;var contexts=new Dictionary<string,long>(StringComparer.Ordinal);
        for(ulong i=0;i<count;i++)
        {
            var key=ReadString(reader);var type=reader.ReadUInt32();
            if(type==8&&key=="general.architecture")architecture=ReadString(reader);
            else if(type is 4 or 5 or 10 or 11&&key.EndsWith(".context_length",StringComparison.Ordinal))contexts[key]=ReadInteger(reader,type);
            else SkipValue(reader,type);
        }
        if(string.IsNullOrWhiteSpace(architecture)||!contexts.TryGetValue($"{architecture}.context_length",out var value)||value<512||value>int.MaxValue)throw new InvalidDataException(AppText.Pick("В GGUF отсутствует корректный максимальный размер контекста.","GGUF is missing a valid maximum context length."));
        return(int)value;
    }

    static (long AvailableMiB,long BudgetMiB) GetBudget(){var status=new MemoryStatus{Length=(uint)Marshal.SizeOf<MemoryStatus>()};if(!GlobalMemoryStatusEx(ref status))throw new InvalidOperationException("Windows не сообщил доступный объём оперативной памяти.");var available=(long)(status.AvailablePhysical/1048576);return(available,Math.Min(AbsoluteBudgetMiB,Math.Max(0,available-WindowsReserveMiB)));}
    static int AlignUp(int value)=>checked((value+Alignment-1)/Alignment*Alignment);
    static string ReadString(BinaryReader reader){var length=reader.ReadUInt64();if(length>16*1024*1024)throw new InvalidDataException("Некорректная строка в GGUF.");return Encoding.UTF8.GetString(reader.ReadBytes((int)length));}
    static long ReadInteger(BinaryReader reader,uint type)=>type switch{4=>reader.ReadUInt32(),5=>reader.ReadInt32(),10=>checked((long)reader.ReadUInt64()),11=>reader.ReadInt64(),_=>throw new InvalidDataException()};
    static void SkipValue(BinaryReader reader,uint type){switch(type){case 0:case 1:case 7:reader.BaseStream.Seek(1,SeekOrigin.Current);break;case 2:case 3:reader.BaseStream.Seek(2,SeekOrigin.Current);break;case 4:case 5:case 6:reader.BaseStream.Seek(4,SeekOrigin.Current);break;case 8:reader.BaseStream.Seek(checked((long)reader.ReadUInt64()),SeekOrigin.Current);break;case 9:var element=reader.ReadUInt32();var count=reader.ReadUInt64();for(ulong i=0;i<count;i++)SkipValue(reader,element);break;case 10:case 11:case 12:reader.BaseStream.Seek(8,SeekOrigin.Current);break;default:throw new InvalidDataException($"Неизвестный тип метаданных GGUF: {type}.");}}
    [GeneratedRegex(@"(?m)^Host\s+(\d+)\s+(\d+)\s+(\d+)\s*$",RegexOptions.CultureInvariant)]private static partial Regex HostMemoryLine();
    [StructLayout(LayoutKind.Sequential)]struct MemoryStatus{public uint Length;public uint MemoryLoad;public ulong TotalPhysical;public ulong AvailablePhysical;public ulong TotalPageFile;public ulong AvailablePageFile;public ulong TotalVirtual;public ulong AvailableVirtual;public ulong AvailableExtendedVirtual;}
    [DllImport("kernel32.dll",SetLastError=true)][return:MarshalAs(UnmanagedType.Bool)]static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);
}
