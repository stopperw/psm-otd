using System.Text.Json.Serialization;

namespace PSM.OTD;

#pragma warning disable CS8618

public static class NetCode
{
    public const uint CompatibleVersion = 2;
}

public static class C2SPackets
{
    public interface IPacket {}
        
    public class Hi : IPacket
    {
        [JsonPropertyName("type")] public string Type { get; set; } = "Hi";
        [JsonPropertyName("name")] public string Name { get; set; }
    }
    
    public class TabletEvent : IPacket
    {
        [JsonPropertyName("type")] public string Type { get; set; } = "TabletEvent";
        [JsonPropertyName("status")] public uint Status { get; set; }
        [JsonPropertyName("buttons")] public uint Buttons { get; set; }
        [JsonPropertyName("x")] public int X { get; set; }
        [JsonPropertyName("y")] public int Y { get; set; }
        [JsonPropertyName("z")] public int Z { get; set; }
        [JsonPropertyName("normal_pressure")] public int NormalPressure { get; set; }
        [JsonPropertyName("tangential_pressure")] public int TangentialPressure { get; set; }
        /// <summary>Wintab azimuth, tenths of a degree (0..3600).</summary>
        [JsonPropertyName("azimuth")] public int Azimuth { get; set; }
        /// <summary>Wintab altitude, tenths of a degree (0..900, 900 = pen perpendicular to tablet).</summary>
        [JsonPropertyName("altitude")] public int Altitude { get; set; }
        /// <summary>Wintab twist, tenths of a degree (0..3600).</summary>
        [JsonPropertyName("twist")] public int Twist { get; set; }
    }
    
    public class Proximity : IPacket
    {
        [JsonPropertyName("type")] public string Type { get; set; } = "Proximity";
        [JsonPropertyName("value")] public bool Value { get; set; }
    }
}

public static class S2CPackets
{
    public class TypeBase
    {
        [JsonPropertyName("type")]
        public string Type { get; set; }
    }
    
    public class Hi
    {
        [JsonPropertyName("compatible")]
        public uint Compatible { get; set; }
    }
}
