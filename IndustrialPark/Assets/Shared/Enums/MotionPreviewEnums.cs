namespace IndustrialPark.Assets
{
    public enum CurrentMovementAction
    {
        StartWait,
        Going,
        EndWait,
        GoingBack
    }

    public enum EMovementType : byte
    {
        Slide = 0,
        Rotate = 1,
        SlideAndRotate = 2,
        SlideThenRotate = 3,
        RotateThenSlide = 4,
        Scale = 5
    }

    public enum EMechanismFlags : byte
    {
        None = 0,
        ReturnToStart = 1,
        DontLoop = 2,
        ReturnToStartAndDontLoop = 3
    }
}
