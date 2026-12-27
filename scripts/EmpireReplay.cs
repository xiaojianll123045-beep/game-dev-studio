using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;

public sealed partial class EmpireState
{
    // Business identifiers (prototype, hub, action) are scenario keys. Resolve the game's display-named
    // firms to their persistent roster slots before including cases or cross-licenses in the digest.
    public string ReplayDigest(Func<string,int> rivalSlot)
    {
        using var stream=new MemoryStream();
        using(var writer=new Utf8JsonWriter(stream)){
            var state=JsonSerializer.SerializeToElement(this);
            writer.WriteStartObject();
            foreach(var field in state.EnumerateObject().OrderBy(p=>p.Name,StringComparer.Ordinal)){
                if(field.Name is nameof(History) or nameof(Patents))continue;
                writer.WritePropertyName(field.Name);
                if(field.Name==nameof(Licenses)){
                    writer.WriteStartArray();foreach(var license in Licenses.OrderBy(p=>rivalSlot(p.Key))){writer.WriteStartArray();writer.WriteNumberValue(rivalSlot(license.Key));writer.WriteNumberValue(license.Value);writer.WriteEndArray();}writer.WriteEndArray();
                }else Stable(writer,field.Value,rivalSlot);
            }
            writer.WriteEndObject();
        }
        return Convert.ToHexString(SHA256.HashData(stream.ToArray()));
    }
    private static void Stable(Utf8JsonWriter writer,JsonElement value,Func<string,int> rivalSlot){
        switch(value.ValueKind){
            case JsonValueKind.Object:
                bool namedOrder = value.TryGetProperty(nameof(EmpireCommission.Step), out var step) && step.ValueKind == JsonValueKind.Number &&
                    (EmpireOrderStep)step.GetInt32() is EmpireOrderStep.Hosting or EmpireOrderStep.Court;
                writer.WriteStartObject();foreach(var field in value.EnumerateObject().OrderBy(p=>p.Name,StringComparer.Ordinal)){
                    writer.WritePropertyName(field.Name);if((field.Name is nameof(EmpireCase.Target) or nameof(EmpireHostingOrder.Tenant) || namedOrder && field.Name==nameof(EmpireCommission.Subject)) && field.Value.ValueKind==JsonValueKind.String)writer.WriteNumberValue(rivalSlot(field.Value.GetString()));
                    else Stable(writer,field.Value,rivalSlot);
                }writer.WriteEndObject();break;
            case JsonValueKind.Array:
                writer.WriteStartArray();foreach(var item in value.EnumerateArray())Stable(writer,item,rivalSlot);writer.WriteEndArray();break;
            default:value.WriteTo(writer);break;
        }
    }
}
