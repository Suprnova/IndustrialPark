using SharpDX;
using System;

namespace IndustrialPark.Rendering;

public sealed class MovePointMotionEvaluator : IMotionModeEvaluator
{
    private uint movePointId;
    private float movePointSpeed;
    private Vector3 movePointInitialPosition;
    private IMovePointResolver resolver;
    private bool hasCurrentMovePoint;
    private ResolvedMovePoint currentMovePoint;
    private Vector3 oldPosition;
    private Vector3 targetPosition;
    private double delay;

    public MovePointMotionEvaluator(IMovePointResolver resolver = null)
    {
        this.resolver = resolver;
    }

    public MovePointMotionEvaluator(uint movePointId, float speed, Vector3 initialPosition, IMovePointResolver resolver = null)
    {
        this.resolver = resolver;
        Configure(movePointId, speed, initialPosition);
    }

    public double LocalFrameCounter { get; set; }

    public void Configure(uint movePointId, float speed, Vector3 initialPosition)
    {
        this.movePointId = movePointId;
        movePointSpeed = speed;
        movePointInitialPosition = initialPosition;
    }

    public void SetInitialPosition(Vector3 initialPosition)
    {
        movePointInitialPosition = initialPosition;
    }

    public void SetResolver(IMovePointResolver resolver)
    {
        this.resolver = resolver;
    }

    public void Reset()
    {
        if (resolver != null && resolver.TryResolveMovePoint(movePointId, out var resolved))
        {
            hasCurrentMovePoint = true;
            currentMovePoint = resolved;
            delay = float.IsFinite(resolved.Delay) && resolved.Delay > 0f ? resolved.Delay * 60.0 : 0.0;
            targetPosition = resolved.Position;
            oldPosition = targetPosition;
        }
        else
        {
            hasCurrentMovePoint = false;
            currentMovePoint = default;
            delay = 0.0;
            oldPosition = movePointInitialPosition;
            targetPosition = movePointInitialPosition;
        }

        LocalFrameCounter = 0.0;
    }

    public void Update(double frames)
    {
        if (!double.IsFinite(frames))
            return;

        if (delay > 0.0)
            delay -= frames;
        else
            LocalFrameCounter += frames;
    }

    public Matrix PlatLocalTranslation()
    {
        if (delay <= 0.0 && hasCurrentMovePoint)
        {
            float distance = Vector3.Distance(oldPosition, targetPosition);
            float speedPerFrame = Math.Abs(movePointSpeed) / 60f;
            float t;
            if (!float.IsFinite(distance) || distance <= 0f || !float.IsFinite(speedPerFrame) || speedPerFrame <= 0f)
            {
                t = 1f;
            }
            else if (!double.IsFinite(LocalFrameCounter) || LocalFrameCounter <= 0.0)
            {
                t = 0f;
            }
            else
            {
                double durationFrames = distance / speedPerFrame;
                t = !double.IsFinite(durationFrames) || durationFrames <= 0.0
                    ? 1f
                    : MathUtil.Clamp((float)(LocalFrameCounter / durationFrames), 0f, 1f);
            }

            Vector3 newPosition = Vector3.Lerp(oldPosition, targetPosition, t);

            if (Vector3.Distance(newPosition, targetPosition) < 0.05f)
            {
                LocalFrameCounter = 0.0;
                oldPosition = targetPosition;

                if (currentMovePoint.HasNextMovePoint &&
                    resolver != null &&
                    resolver.TryResolveMovePoint(currentMovePoint.FirstNextMovePointId, out var nextMovePoint))
                {
                    currentMovePoint = nextMovePoint;
                    targetPosition = nextMovePoint.Position;
                    delay = float.IsFinite(nextMovePoint.Delay) && nextMovePoint.Delay > 0f ? nextMovePoint.Delay * 60.0 : 0.0;
                }
                else
                {
                    Reset();
                }
            }

            return MotionPreviewMath.IsFinite(newPosition) ? Matrix.Translation(newPosition) : Matrix.Identity;
        }

        return MotionPreviewMath.IsFinite(oldPosition) ? Matrix.Translation(oldPosition) : Matrix.Identity;
    }

    public Matrix PlatLocalRotation() => Matrix.Identity;
}
