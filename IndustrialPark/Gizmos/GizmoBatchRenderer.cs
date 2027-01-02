using SharpDX;
using SharpDX.Direct3D;
using SharpDX.Direct3D11;
using System;
using IndustrialPark.Rendering;

namespace IndustrialPark.Gizmos;

public sealed class GizmoBatchRenderer
{
    private readonly GizmoBase[] gizmoDrawBuffer = new GizmoBase[6];

    public void RenderGizmoBatch(SharpRenderer renderer, GizmoBase[] gizmos, bool sortByCameraDistance, bool isMovingGizmo)
    {
        if (renderer == null || gizmos == null || gizmos.Length == 0)
            return;

        int count = Math.Min(gizmos.Length, gizmoDrawBuffer.Length);

        if (sortByCameraDistance)
        {
            Vector3 cameraPos = renderer.Camera.Position;
            Span<float> distances = stackalloc float[count];
            for (int i = 0; i < count; i++)
            {
                gizmoDrawBuffer[i] = gizmos[i];
                distances[i] = gizmos[i].GetDistance(cameraPos);
            }

            // Stable insertion sort descending (back-to-front)
            for (int i = 1; i < count; i++)
            {
                GizmoBase currentGizmo = gizmoDrawBuffer[i];
                float currentDist = distances[i];
                int j = i - 1;
                while (j >= 0 && distances[j] < currentDist)
                {
                    gizmoDrawBuffer[j + 1] = gizmoDrawBuffer[j];
                    distances[j + 1] = distances[j];
                    j--;
                }
                gizmoDrawBuffer[j + 1] = currentGizmo;
                distances[j + 1] = currentDist;
            }
        }
        else
        {
            for (int i = 0; i < count; i++)
                gizmoDrawBuffer[i] = gizmos[count - 1 - i];
        }

        renderer.device.SetFillModeSolid();
        renderer.device.SetCullModeNone();
        renderer.device.SetBlendStateAlphaBlend();
        renderer.device.ApplyRasterState();
        renderer.device.SetDepthStateNone();
        renderer.device.UpdateAllStates();
        try
        {
            renderer.device.SetVertexShaderConstantBuffer(renderer.basicBuffer.Buffer);
            renderer.basicShader.Apply();

            bool anyLines = false;
            for (int i = 0; i < count; i++)
            {
                var gizmo = gizmoDrawBuffer[i];
                gizmo.DrawMesh(renderer, isMovingGizmo);
                if (gizmo.HasLine)
                    anyLines = true;
            }

            if (anyLines && renderer.GizmoVertexBuffer != null)
            {
                renderer.device.SetPrimitiveTopology(PrimitiveTopology.LineList);
                renderer.device.SetVertexBuffer(renderer.GizmoVertexBuffer, 12, 0);

                for (int i = 0; i < count; i++)
                {
                    var gizmo = gizmoDrawBuffer[i];
                    if (gizmo.HasLine)
                        gizmo.DrawAxisLine(renderer, isMovingGizmo);
                }
            }
        }
        finally
        {
            renderer.device.SetFillModeDefault();
            renderer.device.ApplyRasterState();
            renderer.device.SetDefaultDepthState();
            renderer.device.UpdateAllStates();
        }
    }
}
