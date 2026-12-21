using UnityEngine;
using UnityEngine.Rendering.Universal;

public sealed class StaffCastingTraceRenderer : RenderObjects
{
    public const string TraceLayerName = "StaffCastingTrace";

    public override void Create()
    {
        settings.passTag = "Colored Staff Trace";
        settings.Event = RenderPassEvent.AfterRenderingPostProcessing;
        settings.filterSettings.RenderQueueType = RenderQueueType.Transparent;
        settings.filterSettings.LayerMask = LayerMask.GetMask(TraceLayerName);
        settings.overrideMode = RenderObjectsSettings.OverrideMaterialMode.None;
        base.Create();
    }

    public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
    {
        if (StaffLightningPostFX.IsDrawingFocusActive)
            base.AddRenderPasses(renderer, ref renderingData);
    }
}
