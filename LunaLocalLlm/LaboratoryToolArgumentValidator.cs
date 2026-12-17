using System.Text.Json;
using System.Text.Json.Nodes;

namespace LunaLocalLlm;

internal static class LaboratoryToolArgumentValidator
{
    public static IReadOnlyDictionary<string,JsonElement> CreateSchemas(IReadOnlyList<object> tools,bool allowLegacyPythonPath=false)
    {
        var schemas=new Dictionary<string,JsonElement>(StringComparer.Ordinal);
        foreach(var tool in tools)
        {
            using var document=JsonDocument.Parse(JsonSerializer.Serialize(tool));
            var function=document.RootElement.GetProperty("function");
            var name=function.GetProperty("name").GetString()??throw new InvalidOperationException("Tool definition has no name.");
            schemas.Add(name,function.GetProperty("parameters").Clone());
        }
        if(allowLegacyPythonPath&&schemas.TryGetValue("python_environment",out var python))
        {
            var schema=JsonNode.Parse(python.GetRawText())!.AsObject();
            schema["properties"]!["path"]=new JsonObject{["type"]="string"};
            schemas["python_environment"]=JsonSerializer.SerializeToElement(schema);
        }
        return schemas;
    }

    public static string? Validate(string name,JsonElement arguments,IReadOnlyDictionary<string,JsonElement> schemas)
    {
        if(!schemas.TryGetValue(name,out var schema))return $"unknown tool '{name}'";
        if(arguments.ValueKind!=JsonValueKind.Object)return "arguments must be a JSON object";
        if(!schema.TryGetProperty("properties",out var properties)||properties.ValueKind!=JsonValueKind.Object)return null;

        if(schema.TryGetProperty("required",out var required)&&required.ValueKind==JsonValueKind.Array)
            foreach(var item in required.EnumerateArray())
                if(item.ValueKind==JsonValueKind.String&&!arguments.TryGetProperty(item.GetString()!,out _))return $"required property '{item.GetString()}' is missing";

        foreach(var property in arguments.EnumerateObject())
        {
            if(properties.TryGetProperty(property.Name,out var propertySchema))
            {
                var error=ValidateValue(property.Value,propertySchema,property.Name);
                if(error is not null)return error;
                continue;
            }
            if(schema.TryGetProperty("additionalProperties",out var additional))
            {
                if(additional.ValueKind==JsonValueKind.False)return $"unexpected property '{property.Name}'";
                if(additional.ValueKind==JsonValueKind.Object)
                {
                    var error=ValidateValue(property.Value,additional,property.Name);
                    if(error is not null)return error;
                }
            }
        }
        return null;
    }

    static string? ValidateValue(JsonElement value,JsonElement schema,string path)
    {
        if(schema.TryGetProperty("type",out var typeElement)&&typeElement.ValueKind==JsonValueKind.String)
        {
            var type=typeElement.GetString();
            var valid=type switch
            {
                "string"=>value.ValueKind==JsonValueKind.String,
                "integer"=>value.ValueKind==JsonValueKind.Number&&value.TryGetInt64(out _),
                "number"=>value.ValueKind==JsonValueKind.Number,
                "boolean"=>value.ValueKind is JsonValueKind.True or JsonValueKind.False,
                "array"=>value.ValueKind==JsonValueKind.Array,
                "object"=>value.ValueKind==JsonValueKind.Object,
                _=>true
            };
            if(!valid)return $"'{path}' must be {type}";
        }

        if(schema.TryGetProperty("enum",out var choices)&&choices.ValueKind==JsonValueKind.Array
            &&!choices.EnumerateArray().Any(choice=>choice.ValueKind==value.ValueKind&&choice.GetRawText()==value.GetRawText()))
            return $"'{path}' has a value outside the allowed choices";

        if(value.ValueKind==JsonValueKind.Array&&schema.TryGetProperty("items",out var itemSchema))
        {
            var index=0;
            foreach(var item in value.EnumerateArray())
            {
                var error=ValidateValue(item,itemSchema,$"{path}[{index}]");
                if(error is not null)return error;
                index++;
            }
        }

        if(value.ValueKind==JsonValueKind.Object&&schema.TryGetProperty("additionalProperties",out var nestedAdditional)&&nestedAdditional.ValueKind==JsonValueKind.Object)
            foreach(var property in value.EnumerateObject())
            {
                var error=ValidateValue(property.Value,nestedAdditional,$"{path}.{property.Name}");
                if(error is not null)return error;
            }

        return null;
    }
}
