using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;

namespace StartIconStudio.Helpers;

/// <summary>
/// 基于 Windows.UI.Composition 的 Fluent 风格过渡动画封装。
/// 曲线与时长对照 WinUI 3 动效指南：入场减速曲线 cubic-bezier(0.1, 0.9, 0.2, 1)。
/// 所有动画都设成 StopBehavior.SetToFinalValue：被打断时直接落到终态，
/// 不会把元素留在“半透明 + 偏移”的中间状态。
/// </summary>
public static class FluentMotion
{
    private static readonly TimeSpan Short = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan Medium = TimeSpan.FromMilliseconds(320);

    private static CubicBezierEasingFunction Decelerate(Compositor compositor) =>
        compositor.CreateCubicBezierEasingFunction(new Vector2(0.1f, 0.9f), new Vector2(0.2f, 1.0f));

    /// <summary>元素自下而上淡入（带可选的起始位移与延迟）。</summary>
    public static void FadeSlideIn(UIElement element, int index = 0, double stepMs = 36, double offsetY = 14)
    {
        var visual = ElementCompositionPreview.GetElementVisual(element);
        var compositor = visual.Compositor;
        var easing = Decelerate(compositor);
        var delay = TimeSpan.FromMilliseconds(stepMs * index);

        var fade = compositor.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(0f, 0f);
        fade.InsertKeyFrame(1f, 1f, easing);
        fade.DelayTime = delay;
        fade.Duration = Medium;
        // 页面在动画播到一半被切走时，动画会被停掉；默认行为是把元素留在半透明状态，
        // 回到页面就变成「标题不见了」。强制停到终态值，任何中断都不会留下残影。
        fade.StopBehavior = AnimationStopBehavior.SetToFinalValue;

        var slide = compositor.CreateVector3KeyFrameAnimation();
        slide.InsertKeyFrame(0f, new Vector3(0f, (float)offsetY, 0f));
        slide.InsertKeyFrame(1f, Vector3.Zero, easing);
        slide.DelayTime = delay;
        slide.Duration = Medium;
        slide.StopBehavior = AnimationStopBehavior.SetToFinalValue;

        visual.Opacity = 0f;
        visual.StartAnimation("Opacity", fade);
        visual.StartAnimation("Offset", slide);
    }

    /// <summary>元素轻微放大淡入，用于图标预览等强调目标。</summary>
    public static void PopIn(UIElement element, int index = 0, double stepMs = 26)
    {
        var visual = ElementCompositionPreview.GetElementVisual(element);
        var compositor = visual.Compositor;
        var easing = Decelerate(compositor);
        var delay = TimeSpan.FromMilliseconds(stepMs * index);

        visual.CenterPoint = new Vector3(
            (float)element.ActualSize.X / 2f,
            (float)element.ActualSize.Y / 2f,
            0f);

        var fade = compositor.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(0f, 0f);
        fade.InsertKeyFrame(1f, 1f, easing);
        fade.DelayTime = delay;
        fade.Duration = Short;
        fade.StopBehavior = AnimationStopBehavior.SetToFinalValue;

        var scale = compositor.CreateVector3KeyFrameAnimation();
        scale.InsertKeyFrame(0f, new Vector3(0.88f, 0.88f, 1f));
        scale.InsertKeyFrame(1f, Vector3.One, easing);
        scale.DelayTime = delay;
        scale.Duration = Short;
        scale.StopBehavior = AnimationStopBehavior.SetToFinalValue;

        visual.Opacity = 0f;
        visual.StartAnimation("Opacity", fade);
        visual.StartAnimation("Scale", scale);
    }

    /// <summary>对容器内一组子元素做错峰入场。</summary>
    public static void StaggerChildren(Panel panel, double stepMs = 36, double offsetY = 14)
    {
        var i = 0;
        foreach (var child in panel.Children)
        {
            if (child is UIElement element)
            {
                FadeSlideIn(element, i++, stepMs, offsetY);
            }
        }
    }
}
