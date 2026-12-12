using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Services.Serialization
{
    /// <summary>
    /// Deserializes Supabase PostgREST nested relations that may arrive as either a JSON object (1-to-1 FK) or a JSON array (1-to-many FK).
    /// </summary>
    internal sealed class SingleOrListJsonConverter<T> : JsonConverter<List<T>?>
    {
        public override List<T>? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.Null)
                return null;

            if (reader.TokenType == JsonTokenType.StartArray)
            {
                var list = new List<T>();
                while (reader.Read())
                {
                    if (reader.TokenType == JsonTokenType.EndArray)
                        return list;

                    var item = JsonSerializer.Deserialize<T>(ref reader, options);
                    if (item != null)
                        list.Add(item);
                }
                return list;
            }

            if (reader.TokenType == JsonTokenType.StartObject)
            {
                var single = JsonSerializer.Deserialize<T>(ref reader, options);
                return single != null ? new List<T> { single } : new List<T>();
            }

            reader.Skip();
            return null;
        }

        public override void Write(Utf8JsonWriter writer, List<T>? value, JsonSerializerOptions options)
        {
            JsonSerializer.Serialize(writer, value, options);
        }
    }
}
