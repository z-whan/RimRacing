using System;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RimRacing.Core;

// Waylith's numeric JSON writer keeps 15 significant digits. A service reload
// must reproduce the full integrator, including driver form and lateral joins.
internal static class RacePersistence {
    sealed class ExactDouble : JsonConverter<double> {
        public override double Read(ref Utf8JsonReader reader,Type type,JsonSerializerOptions options){
            if(reader.TokenType==JsonTokenType.Number)return reader.GetDouble();
            if(reader.TokenType==JsonTokenType.String && long.TryParse(reader.GetString(),NumberStyles.AllowHexSpecifier,
                CultureInfo.InvariantCulture,out long bits))return BitConverter.Int64BitsToDouble(bits);
            throw new JsonException("Expected a binary64 field");
        }
        public override void Write(Utf8JsonWriter writer,double value,JsonSerializerOptions options)=>
            writer.WriteStringValue(BitConverter.DoubleToInt64Bits(value).ToString("X16",CultureInfo.InvariantCulture));
    }
    internal static readonly JsonSerializerOptions Motion=Options(true),Weekend=Options(false);
    static JsonSerializerOptions Options(bool fields){
        var opts=new JsonSerializerOptions{IncludeFields=fields,IgnoreReadOnlyProperties=true};
        opts.Converters.Add(new ExactDouble());return opts;
    }
}
