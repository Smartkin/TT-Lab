using System;
using GlmSharp;
using Silk.NET.Maths;
using TT_Lab.Extensions;
using TT_Lab.Util;
using Twinsanity.TwinsanityInterchange.Common.Animation;
using Twinsanity.TwinsanityInterchange.Common.DynamicScenery;

namespace TT_Lab.Rendering.Objects;

internal class DynamicSceneryMesh : Renderable
{
    private readonly Mesh _mesh;
    private readonly TwinDynamicSceneryAnimation _animation;
    private int _currentAnimationFrame = 0;
    private readonly float _animationFps;
    private float _frameFraction = 0.0f;
    private float _frameDisplacement = 0.0f;
    // The animation's seventh channel shows the instance once its value goes above a half and hides it once the value goes below,
    // the instance starts shown (the decomp's LoadDynamicScenery and DynamicSceneryNode::Animate)
    private const float ShownAbove = 0.5f;
    private bool _isShown = true;

    // The game plays dynamic scenery at 25 frames a second (the decomp's ModelFramesPerSecond)
    public DynamicSceneryMesh(RenderContext context, Mesh mesh, TwinDynamicSceneryAnimation animation, float fps = 25.0f) : base(context)
    {
        _mesh = mesh;
        _animation = animation;
        _animationFps = fps;
        AddChild(mesh);
    }

    // The model's box in its own space, which its animation moves along with it
    public vec3 BoundsMin { get; init; }
    public vec3 BoundsMax { get; init; }

    public mat4 ModelTransform => _mesh.WorldTransform;

    internal override bool DoesUpdates => true;

    private protected override void UpdateSelf(float delta)
    {
        base.UpdateSelf(delta);
        
        var nextFrame = (ushort)Math.Min(_currentAnimationFrame + 1, _animation.TotalFrames - 1);
        if (_currentAnimationFrame == _animation.TotalFrames - 1)
        {
            nextFrame = 0;
        }
        
        var interpolationLength = 1.0f / _animationFps;
        _frameFraction += delta;
        _frameDisplacement = _frameFraction / interpolationLength;
        if (_frameFraction >= interpolationLength)
        {
            _frameDisplacement = 0;
            _frameFraction = 0;
            if (nextFrame == 0)
            {
                _currentAnimationFrame = 0;
                nextFrame = 1;
            }
            else
            {
                _currentAnimationFrame = (ushort)Math.Min(_currentAnimationFrame + 1, _animation.TotalFrames - 1);
                nextFrame = (ushort)Math.Min(_currentAnimationFrame + 1, _animation.TotalFrames - 1);
            }
        }

        if (nextFrame == _currentAnimationFrame)
        {
            nextFrame = 0;
        }

        var (translation, rotation, shown) = GetTransformFromAnimation(nextFrame);
        _mesh.SetPosition(vec3.Zero);
        _mesh.LocalTransform = mat4.Translate(translation) * rotation.ToMat4;
        if (shown > ShownAbove)
        {
            _isShown = true;
        }
        else if (shown < ShownAbove)
        {
            _isShown = false;
        }

        var isDrawn = IsVisible && _isShown;
        if (_mesh.IsVisible != isDrawn)
        {
            _mesh.IsVisible = isDrawn;
        }
    }

    private (vec3, quat, float) GetTransformFromAnimation(int nextFrame)
    {
        if (_animation.ModelSettings.Count <= 0)
        {
            return (vec3.Zero, quat.Identity, 1.0f);
        }
        var model = _animation.ModelSettings[0];
        var staticIndex = model.StaticTransformationIndex;
        var animatedIndexCurrentFrame = model.AnimationTransformationIndex;
        var animatedIndexNextFrame = animatedIndexCurrentFrame;
        var currentTranslation = vec3.Zero;
        var nextTranslation = vec3.Zero;
        var currentRotation = vec3.Zero;
        var nextRotation = vec3.Zero;
        float currentShown;
        float nextShown;
        var transformChoiceX = model.TranslateX;
        var transformChoiceY = model.TranslateY;
        var transformChoiceZ = model.TranslateZ;
        var rotationChoiceX = model.RotateX;
        var rotationChoiceY = model.RotateY;
        var rotationChoiceZ = model.RotateZ;
        var shownChoice = model.Shown;
        if (transformChoiceX == Enums.TransformType.Animated)
        {
            currentTranslation.x = _animation.AnimatedTransformations[_currentAnimationFrame].TransformationValues[animatedIndexCurrentFrame++];
            nextTranslation.x = _animation.AnimatedTransformations[nextFrame].TransformationValues[animatedIndexNextFrame++];
        }
        else
        {
            currentTranslation.x = _animation.StaticTransformations[staticIndex].Value;
            nextTranslation.x = _animation.StaticTransformations[staticIndex++].Value;
        }
        
        if (transformChoiceY == Enums.TransformType.Animated)
        {
            currentTranslation.y = _animation.AnimatedTransformations[_currentAnimationFrame].TransformationValues[animatedIndexCurrentFrame++];
            nextTranslation.y = _animation.AnimatedTransformations[nextFrame].TransformationValues[animatedIndexNextFrame++];
        }
        else
        {
            currentTranslation.y = _animation.StaticTransformations[staticIndex].Value;
            nextTranslation.y = _animation.StaticTransformations[staticIndex++].Value;
        }
        
        if (transformChoiceZ == Enums.TransformType.Animated)
        {
            currentTranslation.z = _animation.AnimatedTransformations[_currentAnimationFrame].TransformationValues[animatedIndexCurrentFrame++];
            nextTranslation.z = _animation.AnimatedTransformations[nextFrame].TransformationValues[animatedIndexNextFrame++];
        }
        else
        {
            currentTranslation.z = _animation.StaticTransformations[staticIndex].Value;
            nextTranslation.z = _animation.StaticTransformations[staticIndex++].Value;
        }

        if (rotationChoiceX == Enums.TransformType.Animated)
        {
            currentRotation.x = (_animation.AnimatedTransformations[_currentAnimationFrame].TransformationValues[animatedIndexCurrentFrame++]);
            nextRotation.x = (_animation.AnimatedTransformations[nextFrame].TransformationValues[animatedIndexNextFrame++]);
        }
        else
        {
            currentRotation.x = (_animation.StaticTransformations[staticIndex].Value);
            nextRotation.x = (_animation.StaticTransformations[staticIndex++].Value);
        }
        
        if (rotationChoiceY == Enums.TransformType.Animated)
        {
            currentRotation.y = (_animation.AnimatedTransformations[_currentAnimationFrame].TransformationValues[animatedIndexCurrentFrame++]);
            nextRotation.y = (_animation.AnimatedTransformations[nextFrame].TransformationValues[animatedIndexNextFrame++]);
        }
        else
        {
            currentRotation.y = (_animation.StaticTransformations[staticIndex].Value);
            nextRotation.y = (_animation.StaticTransformations[staticIndex++].Value);
        }
        
        if (rotationChoiceZ == Enums.TransformType.Animated)
        {
            currentRotation.z = (_animation.AnimatedTransformations[_currentAnimationFrame].TransformationValues[animatedIndexCurrentFrame++]);
            nextRotation.z = (_animation.AnimatedTransformations[nextFrame].TransformationValues[animatedIndexNextFrame++]);
        }
        else
        {
            currentRotation.z = (_animation.StaticTransformations[staticIndex].Value);
            nextRotation.z = (_animation.StaticTransformations[staticIndex++].Value);
        }
        
        if (shownChoice == Enums.TransformType.Animated)
        {
            currentShown = _animation.AnimatedTransformations[_currentAnimationFrame].TransformationValues[animatedIndexCurrentFrame];
            nextShown = _animation.AnimatedTransformations[nextFrame].TransformationValues[animatedIndexNextFrame];
        }
        else
        {
            currentShown = _animation.StaticTransformations[staticIndex].Value;
            nextShown = currentShown;
        }

        var currentRotQuat = new quat(currentRotation);
        var nextRotQuat = new quat(nextRotation);
        var resultRotation = GlmExtensions.SLerpSafe(currentRotQuat, nextRotQuat, _frameDisplacement);
        var resultTranslation = MathExtension.Lerp(currentTranslation, nextTranslation, _frameDisplacement);
        var resultShown = currentShown + (nextShown - currentShown) * _frameDisplacement;

        return (resultTranslation, resultRotation, resultShown);
    }
}