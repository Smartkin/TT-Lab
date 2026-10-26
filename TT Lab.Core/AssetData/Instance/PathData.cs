using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using GlmSharp;
using TT_Lab.Assets;
using TT_Lab.Assets.Factory;
using TT_Lab.Attributes;
using TT_Lab.Extensions;
using Twinsanity.TwinsanityInterchange.Common;
using Twinsanity.TwinsanityInterchange.Interfaces;
using Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Layout;

namespace TT_Lab.AssetData.Instance;

internal class PathData : AbstractAssetData
{
    public const int MinPoints = 4;

    private readonly object _parametersLock = new();
    private vec3[] _parametersPoints = [];
    private float? _stepLength;

    public PathData(IAsset asset) : base(asset)
    {
        Points = [];
        ArcLengths = [];
        InverseSteps = [];
    }

    public PathData(IAsset asset, ITwinPath path) : this(asset)
    {
        SetTwinItem(path);
    }

    [JsonProperty(Required = Required.Always)]
    [Editable(Hint = "The control points of the path's uniform cubic B-spline, which runs from near the second point to near the second to last: a segment for every point past the third, so the game needs at least 4")]
    public List<Vector3> Points { get; set; }
    
    /// <summary>
    /// Every segment's arc length from the start, made from the points (<see cref="PathParameters"/>), the game's are kept until the
    /// points change
    /// </summary>
    [JsonProperty(Required = Required.Always)]
    public List<Single> ArcLengths { get; set; }

    /// <summary>
    /// 1 over the steps every segment takes, made with the arc lengths
    /// </summary>
    [JsonProperty(Required = Required.Always)]
    public List<Single> InverseSteps { get; set; }

    // Points get edited in place by the inspector and the viewport, so the parameters catch up whenever they're saved or built
    [OnSerializing]
    private void OnSerializing(StreamingContext context) => UpdateParameters();

    [OnDeserialized]
    private void OnDeserialized(StreamingContext context) => KeepParameters();

    internal void UpdateParameters()
    {
        lock (_parametersLock)
        {
            var points = Points.Select(point => point.ToGlm()).ToArray();
            if (points.AsSpan().SequenceEqual(_parametersPoints))
            {
                return;
            }

            _stepLength ??= PathParameters.FindStepLength(ArcLengths, InverseSteps, _parametersPoints.Length - 3) ?? PathParameters.DefaultStepLength;
            (ArcLengths, InverseSteps) = PathParameters.Create(points, _stepLength.Value);
            _parametersPoints = points;
        }
    }

    private void KeepParameters()
    {
        lock (_parametersLock)
        {
            _parametersPoints = Points.Select(point => point.ToGlm()).ToArray();
            _stepLength = null;
        }
    }

    protected override void Dispose(Boolean disposing)
    {
        Points.Clear();
        ArcLengths.Clear();
        InverseSteps.Clear();
    }

    public override void Import(LabURI package, String? variant, Int32? layoutId)
    {
        var path = GetTwinItem<ITwinPath>();
        Points = [];
        foreach (var point in path.PointList)
        {
            Points.Add(new Vector3(point.X, point.Y, point.Z));
        }
        ArcLengths = [..path.ArcLengths];
        InverseSteps = [..path.InverseSteps];
        KeepParameters();
    }

    public override ITwinItem Export(ITwinItemFactory factory)
    {
        if (Points.Count < MinPoints)
        {
            throw new InvalidOperationException($"{Owner.Alias} has {Points.Count} points, the game needs at least {MinPoints}");
        }

        UpdateParameters();
        using var ms = new MemoryStream();
        using var writer = new BinaryWriter(ms);
        writer.Write(Points.Count);
        foreach (var pos in Points.Select(point => new Vector4(point.X, point.Y, point.Z, 1.0f)))
        {
            pos.Write(writer);
        }

        writer.Write(ArcLengths.Count);
        TwinPathParameters.Write(writer, ArcLengths, InverseSteps);

        writer.Flush();
        ms.Position = 0;
        return factory.GeneratePath(ms);
    }
}