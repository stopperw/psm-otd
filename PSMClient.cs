using System.Numerics;
using System.Reflection;
using System.Timers;
using OpenTabletDriver.Plugin;
using OpenTabletDriver.Plugin.Attributes;
using OpenTabletDriver.Plugin.DependencyInjection;
using OpenTabletDriver.Plugin.Output;
using OpenTabletDriver.Plugin.Tablet;
using Timer = System.Timers.Timer;

namespace PSM.OTD;

#pragma warning disable CS8618

[PluginName(DisplayName)]
// ReSharper disable once ClassNeverInstantiated.Global
public class PSMClient : IPositionedPipelineElement<IDeviceReport>, IDisposable
{
    public const string DisplayName = "Pain Studio Mask client";
    public const string Version = "0.1.1";
    
    public static PSMClient? Instance;

    public bool Connected => _active && _connection != null && (_connection?.Connected ?? false);
    
    private bool _active = false;
    private readonly Connection? _connection;
    
    private bool _firstEvent = true;
    private bool _proximity = false;

    public const double ProximityTimerInterval = 2000; // 2000ms (2 sec.)
    [BooleanProperty(
        "Timeout-based proximity loss",
        "Report pen being out of range when there is no packets in the last 2 seconds"
    )]
    [DefaultPropertyValue(true)]
    public bool TimeoutProximity { get; set; } = true;
    [BooleanProperty(
		"Use this option if applications always wrongly think the pen is still in use",
        "Disable automatic proximity"
    )]
    [DefaultPropertyValue(false)]
    public bool DisableAutomaticProximity { get; set; } = false;

    [BooleanProperty(
        "Invert tilt X",
        "Flip the left/right direction of pen tilt if brush direction is mirrored horizontally"
    )]
    [DefaultPropertyValue(false)]
    public bool InvertTiltX { get; set; } = false;
    [BooleanProperty(
        "Invert tilt Y",
        "Flip the up/down direction of pen tilt if brush direction is mirrored vertically"
    )]
    [DefaultPropertyValue(false)]
    public bool InvertTiltY { get; set; } = false;

    private Timer _proximityTimer;
    private Timer ProximityTimer
    {
        get => _proximityTimer;
        set
        {
            _proximityTimer.Stop();
            _proximityTimer.Dispose();
            _proximityTimer = value;
            _proximityTimer.Elapsed += OnProximityTimerElapsed;
            _proximityTimer.Start();
        }
    }

    public PSMClient()
    {
        Log.Write(nameof(PSMClient), $"PSM Client v{Version} enabled!");
        Instance = this;
        _active = true;
        if (_connection != null)
            _connection.Reinit();
        else
            _connection = new Connection();
        _proximityTimer = new Timer(ProximityTimerInterval);
    }
    
    public void Dispose()
    {
        Log.Write(nameof(PSMClient), $"Client disabled.");
        _active = false;
        _proximity = false;
        _connection?.Dispose();
    }
    
    public void Consume(IDeviceReport value)
    {
        if (_firstEvent)
        {
            _firstEvent = false;
            DetectOutputMode();
            string config = ConfigGenerator.GenerateConfig(AbsoluteOutputMode!, Tablet!);
            string pluginFolder = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location)!;
            string configPath = Path.Join(pluginFolder, "psm.json");
            File.WriteAllText(configPath, config);
            Log.Write(nameof(PSMClient), $"Default config for your tablet was written to {configPath}");
			try {
				Log.Write(nameof(PSMClient), $"({Path.GetFullPath(configPath)})");
			} catch (Exception) {}
            Log.Write(nameof(PSMClient), $"Put it in target app's folder alongside PSM's wintab32.dll");
        }

        if (!Connected || _connection == null)
		{
			Emit?.Invoke(value);
			return;
		}

        if (value is IProximityReport proximity)
        {
            // Log.Write(nameof(PSMClient), $"PROX {proximity.HoverDistance} | NEAR: {proximity.NearProximity}");
            UpdateProximity(proximity.NearProximity);
        }

        if (value is OutOfRangeReport outOfRange)
        {
            // Log.Write(nameof(PSMClient), $"Out of range.");
            UpdateProximity(false);
        }

        if (value is ITabletReport report)
        {
            // Log.Write(nameof(PSMClient),
            //     $"TAB {report.Position} | {report.Pressure} | {LogHelper.LogButtons(report.PenButtons)}");
			if (!DisableAutomaticProximity)
			{
				UpdateProximity(true);
			}

            float pressure = report.Pressure;
            float pressureValue = pressure / Tablet!.Properties.Specifications.Pen.MaxPressure;
            int normalPressure = (int)(pressureValue * 32767f);

            bool mainBtn = pressureValue > 0.01f;
            uint buttons = (uint)(mainBtn ? 1 : 0);
            for (int i = 0; i < report.PenButtons.Length; i++)
            {
                buttons |= ((uint)(report.PenButtons[i] ? 1 : 0) << (i + 1));
            }

            float x = report.Position.X;
            float y = report.Position.Y;
            Vector2 areaPos = AbsoluteOutputMode.Output.Position -
                              new Vector2(AbsoluteOutputMode.Output.Width, AbsoluteOutputMode.Output.Height) / 2;
            x -= areaPos.X;
            y -= areaPos.Y;
            
            // Out of range check
            if (
                x < 0 ||
                y < 0 ||
                x > AbsoluteOutputMode.Output.Width ||
                y > AbsoluteOutputMode.Output.Height
            )
			{
				Emit?.Invoke(value);
				return;
			}
            
            int azimuth = 0;
            int altitude = 900; // pen perpendicular to the tablet unless tilt is reported
            if (value is ITiltReport tiltReport)
            {
                (azimuth, altitude) = TiltToWintab(
                    InvertTiltX ? -tiltReport.Tilt.X : tiltReport.Tilt.X,
                    InvertTiltY ? -tiltReport.Tilt.Y : tiltReport.Tilt.Y
                );
            }

            _connection.SendPacket(new C2SPackets.TabletEvent
            {
                Buttons = buttons,
                X = (int)(x * 1000),
                Y = (int)(y * 1000),
                NormalPressure = normalPressure,
                Azimuth = azimuth,
                Altitude = altitude,
                Twist = 0,
            });

            ProximityTimer = new Timer(ProximityTimerInterval);
        }

        Emit?.Invoke(value);
    }

    /// <summary>
    /// Converts X/Y tilt angles (degrees from vertical along each axis, as reported by OTD)
    /// to Wintab azimuth/altitude in tenths of a degree.
    /// Same convention as Qt's Wintab backend, inverted:
    /// tiltX = atan(sin(az)/tan(alt)), tiltY = -atan(cos(az)/tan(alt)).
    /// </summary>
    public static (int azimuth, int altitude) TiltToWintab(float tiltXDeg, float tiltYDeg)
    {
        double tx = Math.Tan(tiltXDeg * Math.PI / 180.0);
        double ty = Math.Tan(tiltYDeg * Math.PI / 180.0);
        double mag = Math.Sqrt(tx * tx + ty * ty);
        if (double.IsNaN(mag) || mag < 1e-9)
            return (0, 900);

        double azimuthDeg = Math.Atan2(tx, -ty) * 180.0 / Math.PI;
        if (azimuthDeg < 0) azimuthDeg += 360.0;
        double altitudeDeg = Math.Atan(1.0 / mag) * 180.0 / Math.PI;

        int az = (int)Math.Round(azimuthDeg * 10.0) % 3600;
        int alt = Math.Clamp((int)Math.Round(altitudeDeg * 10.0), 0, 900);
        return (az, alt);
    }

    private void UpdateProximity(bool value)
    {
        if (value != _proximity && _active && _connection != null)
        {
            _connection.SendPacket(new C2SPackets.Proximity
            {
                Value = value
            });
        }

        _proximity = value;
    }

    private void OnProximityTimerElapsed(object? sender, ElapsedEventArgs e)
    {
        _proximityTimer.Stop();
        _proximityTimer.Dispose();
        if (!TimeoutProximity) return;
        if (!Connected || _connection == null) return;
        UpdateProximity(false);
    }

    public event Action<IDeviceReport>? Emit;
    public PipelinePosition Position => PipelinePosition.PostTransform;
    [TabletReference] public TabletReference Tablet { get; set; }
    [Resolved] public IDriver Driver { get; set; }
    public AbsoluteOutputMode AbsoluteOutputMode { get; set; }

    public void DetectOutputMode()
    {
        if (Driver is not OpenTabletDriver.Driver driver) return;
        IOutputMode output = driver.InputDevices
            .Where(dev => dev?.OutputMode?.Elements?.Contains(this) ?? false)
            .Select(dev => dev?.OutputMode).FirstOrDefault()!;

        if (output is AbsoluteOutputMode absolute)
            AbsoluteOutputMode = absolute;
    }
}
