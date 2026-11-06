namespace OLMVY.Graphics.Camera;

using OpenTK.Mathematics;

/// <summary>
/// Simple 3D camera for tunnel and particle effects.
/// </summary>
public sealed class Camera3D
{
    public Vector3 Position { get; set; } = new Vector3(0, 0, 5);
    public Vector3 Target { get; set; } = Vector3.Zero;
    public Vector3 Up { get; set; } = Vector3.UnitY;
    public float FieldOfView { get; set; } = MathF.PI / 3f;
    public float NearPlane { get; set; } = 0.1f;
    public float FarPlane { get; set; } = 100f;

    public Matrix4 GetViewMatrix() => Matrix4.LookAt(Position, Target, Up);

    public Matrix4 GetProjectionMatrix(float aspectRatio) =>
        Matrix4.CreatePerspectiveFieldOfView(FieldOfView, aspectRatio, NearPlane, FarPlane);

    public void MoveForward(float amount) =>
        Position += Vector3.Normalize(Target - Position) * amount;

    public void MoveRight(float amount)
    {
        var forward = Vector3.Normalize(Target - Position);
        var right = Vector3.Cross(forward, Up);
        Position += right * amount;
    }
}
