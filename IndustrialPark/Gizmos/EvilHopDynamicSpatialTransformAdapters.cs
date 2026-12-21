using EvilHop.Assets;
using IndustrialPark.Archives;
using SharpDX;
using System;

namespace IndustrialPark.Gizmos;

internal sealed class EvilHopDuplicatorTransformAdapter : EvilHopTransformAdapterBase
{
    private readonly DuplicatorAsset duplicator;

    public EvilHopDuplicatorTransformAdapter(AssetHost host, DuplicatorAsset duplicator)
        : base(host)
    {
        this.duplicator = duplicator ?? throw new ArgumentNullException(nameof(duplicator));
    }

    public override bool CanMove => duplicator.Template != null;
    public override bool CanRotate => duplicator.Template != null;
    public override bool CanScale => duplicator.Template != null;

    public override Vector3 Position
    {
        get => duplicator.Template != null ? ToSharp(duplicator.Template.Position) : Vector3.Zero;
        set
        {
            if (duplicator.Template != null)
                duplicator.Template.Position = ToNumerics(value);
        }
    }

    public override Vector3 RotationEulerDegrees
    {
        get => duplicator.Template != null ? RadiansToDegrees(duplicator.Template.Angle) : Vector3.Zero;
        set
        {
            if (duplicator.Template != null)
                duplicator.Template.Angle = DegreesToRadians(value);
        }
    }

    public override Vector3 Scale
    {
        get => duplicator.Template != null ? ToSharp(duplicator.Template.Scale) : Vector3.One;
        set
        {
            if (duplicator.Template != null)
                duplicator.Template.Scale = ToNumerics(value);
        }
    }
}

internal sealed class EvilHopEnemySBTransformAdapter : EvilHopTransformAdapterBase
{
    private readonly DynamicAsset entity;

    public EvilHopEnemySBTransformAdapter(AssetHost host, DynamicAsset entity)
        : base(host)
    {
        if (entity == null)
            throw new ArgumentNullException(nameof(entity));
        if (entity is not (EnemySBDynamicAsset or EnemyIN2DynamicAsset or EnemyRATSDynamicAsset or TrainCarDynamicAsset or CarryingCarryableObjectDynamicAsset))
            throw new ArgumentException($"Dynamic asset '{entity.GetType().Name}' is not a supported entity dynamic asset.", nameof(entity));

        this.entity = entity;
    }

    public override bool CanRotate => true;
    public override bool CanScale => true;

    public override Vector3 Position
    {
        get => entity switch
        {
            EnemySBDynamicAsset sb => ToSharp(sb.Position),
            EnemyIN2DynamicAsset in2 => ToSharp(in2.Position),
            EnemyRATSDynamicAsset rats => ToSharp(rats.Position),
            TrainCarDynamicAsset trainCar => ToSharp(trainCar.Position),
            CarryingCarryableObjectDynamicAsset carryable => ToSharp(carryable.Position),
            _ => Vector3.Zero
        };
        set
        {
            var pos = ToNumerics(value);
            switch (entity)
            {
                case EnemySBDynamicAsset sb: sb.Position = pos; break;
                case EnemyIN2DynamicAsset in2: in2.Position = pos; break;
                case EnemyRATSDynamicAsset rats: rats.Position = pos; break;
                case TrainCarDynamicAsset trainCar: trainCar.Position = pos; break;
                case CarryingCarryableObjectDynamicAsset carryable: carryable.Position = pos; break;
            }
        }
    }

    public override Vector3 RotationEulerDegrees
    {
        get => entity switch
        {
            EnemySBDynamicAsset sb => RadiansToDegrees(sb.Angle),
            EnemyIN2DynamicAsset in2 => RadiansToDegrees(in2.Angle),
            EnemyRATSDynamicAsset rats => RadiansToDegrees(rats.Angle),
            TrainCarDynamicAsset trainCar => RadiansToDegrees(trainCar.Angle),
            CarryingCarryableObjectDynamicAsset carryable => RadiansToDegrees(carryable.Angle),
            _ => Vector3.Zero
        };
        set
        {
            var angle = DegreesToRadians(value);
            switch (entity)
            {
                case EnemySBDynamicAsset sb: sb.Angle = angle; break;
                case EnemyIN2DynamicAsset in2: in2.Angle = angle; break;
                case EnemyRATSDynamicAsset rats: rats.Angle = angle; break;
                case TrainCarDynamicAsset trainCar: trainCar.Angle = angle; break;
                case CarryingCarryableObjectDynamicAsset carryable: carryable.Angle = angle; break;
            }
        }
    }

    public override Vector3 Scale
    {
        get => entity switch
        {
            EnemySBDynamicAsset sb => ToSharp(sb.Scale),
            EnemyIN2DynamicAsset in2 => ToSharp(in2.Scale),
            EnemyRATSDynamicAsset rats => ToSharp(rats.Scale),
            TrainCarDynamicAsset trainCar => ToSharp(trainCar.Scale),
            CarryingCarryableObjectDynamicAsset carryable => ToSharp(carryable.Scale),
            _ => Vector3.One
        };
        set
        {
            var scale = ToNumerics(value);
            switch (entity)
            {
                case EnemySBDynamicAsset sb: sb.Scale = scale; break;
                case EnemyIN2DynamicAsset in2: in2.Scale = scale; break;
                case EnemyRATSDynamicAsset rats: rats.Scale = scale; break;
                case TrainCarDynamicAsset trainCar: trainCar.Scale = scale; break;
                case CarryingCarryableObjectDynamicAsset carryable: carryable.Scale = scale; break;
            }
        }
    }
}

internal sealed class EvilHopPointerTransformAdapter : EvilHopTransformAdapterBase
{
    private readonly PointerDynamicAsset pointer;

    public EvilHopPointerTransformAdapter(AssetHost host, PointerDynamicAsset pointer)
        : base(host)
    {
        this.pointer = pointer ?? throw new ArgumentNullException(nameof(pointer));
    }

    public override bool CanRotate => true;

    public override Vector3 Position
    {
        get => ToSharp(pointer.Position);
        set => pointer.Position = ToNumerics(value);
    }

    public override Vector3 RotationEulerDegrees
    {
        get => new(pointer.Yaw, pointer.Pitch, pointer.Roll);
        set
        {
            pointer.Yaw = value.X;
            pointer.Pitch = value.Y;
            pointer.Roll = value.Z;
        }
    }
}

internal sealed class EvilHopRingTransformAdapter : EvilHopTransformAdapterBase
{
    private readonly RingDynamicAsset ring;

    public EvilHopRingTransformAdapter(AssetHost host, RingDynamicAsset ring)
        : base(host)
    {
        this.ring = ring ?? throw new ArgumentNullException(nameof(ring));
    }

    public override bool CanRotate => true;
    public override bool CanScale => true;

    public override Vector3 Position
    {
        get => ToSharp(ring.Physical.Location);
        set => ring.Physical.Location = ToNumerics(value);
    }

    public override Vector3 RotationEulerDegrees
    {
        get => RadiansToDegrees(ring.Physical.Direction);
        set => ring.Physical.Direction = DegreesToRadians(value);
    }

    public override Vector3 Scale
    {
        get => ToSharp(ring.Physical.Scale);
        set => ring.Physical.Scale = ToNumerics(value);
    }
}

internal sealed class EvilHopSpatialDynaTransformAdapter : EvilHopTransformAdapterBase
{
    private readonly Func<System.Numerics.Vector3> getPosition;
    private readonly Action<System.Numerics.Vector3> setPosition;
    private readonly Func<System.Numerics.Vector3> getRotation;
    private readonly Action<System.Numerics.Vector3> setRotation;
    private readonly bool rotationInDegrees;
    private readonly bool yawOnly;

    public EvilHopSpatialDynaTransformAdapter(
        AssetHost host,
        Func<System.Numerics.Vector3> getPosition,
        Action<System.Numerics.Vector3> setPosition,
        Func<System.Numerics.Vector3> getRotation = null,
        Action<System.Numerics.Vector3> setRotation = null,
        bool rotationInDegrees = false,
        bool yawOnly = false)
        : base(host)
    {
        this.getPosition = getPosition ?? throw new ArgumentNullException(nameof(getPosition));
        this.setPosition = setPosition ?? throw new ArgumentNullException(nameof(setPosition));
        this.getRotation = getRotation;
        this.setRotation = setRotation;
        this.rotationInDegrees = rotationInDegrees;
        this.yawOnly = yawOnly;
    }

    public override bool CanRotate => getRotation != null && setRotation != null;

    public override Vector3 Position
    {
        get => ToSharp(getPosition());
        set => setPosition(ToNumerics(value));
    }

    public override Vector3 RotationEulerDegrees
    {
        get
        {
            if (!CanRotate)
                return Vector3.Zero;

            var rot = getRotation();
            if (yawOnly)
            {
                float yawDegrees = rotationInDegrees ? rot.X : MathUtil.RadiansToDegrees(rot.X);
                return new Vector3(yawDegrees, 0f, 0f);
            }

            return rotationInDegrees ? ToSharp(rot) : RadiansToDegrees(rot);
        }
        set
        {
            if (!CanRotate)
                return;

            if (yawOnly)
            {
                float yaw = rotationInDegrees ? value.X : MathUtil.DegreesToRadians(value.X);
                setRotation(new System.Numerics.Vector3(yaw, 0f, 0f));
                return;
            }

            setRotation(rotationInDegrees ? ToNumerics(value) : DegreesToRadians(value));
        }
    }
}
