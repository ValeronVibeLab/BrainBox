using System.Text;
using System.Text.Json;
using System.Text.Encodings.Web;

namespace LunaLocalLlm;

internal static class ToolResultDelivery
{
    internal const int ResultCharacters=6000, GroupCharacters=24000, MaxPageCharacters=16000;
    internal static readonly JsonSerializerOptions TextJson=new(){Encoder=JavaScriptEncoder.UnsafeRelaxedJsonEscaping};
    internal sealed record Delivery(string Text,int OriginalCharacters,bool Partial);

    internal static Delivery Prepare(string text,Guid id,int available)
    {
        int limit=Math.Clamp(available,0,ResultCharacters);
        if(text.Length<=limit)return new(text,text.Length,false);
        int count=Math.Min(limit,text.Length);
        if(count>0&&char.IsHighSurrogate(text[count-1]))count--;
        string preview=text[..count];
        string header=$"[Неполный результат: {count}/{text.Length} символов; result_id={id:D}. "+
            $"Для продолжения вызови read_lines с result_id и offset_chars={count}. "+
            "Оригинал сохранён; отсутствие сведений в этой части не означает их отсутствия в оригинале.]\n";
        return new(header+preview,text.Length,true);
    }

    internal static string Page(string text,Guid id,int offset,int size)
    {
        if(offset<0||offset>text.Length)return "ERROR: offset_chars вне границ результата.";
        int end=(int)Math.Min(text.Length,(long)offset+Math.Clamp(size,1,MaxPageCharacters));
        if(end<text.Length&&end>offset&&char.IsHighSurrogate(text[end-1]))
            end=end==offset+1?end+1:end-1;
        return $"[result_id={id:D}; total_chars={text.Length}; offset_chars={offset}; returned_chars={end-offset}; "+
            $"complete={end==text.Length}; next_offset_chars={(end==text.Length?"none":end.ToString())}]\n"+text[offset..end];
    }
}
