
using Godot;

// Simple fly camera so I can move around and look at the tree preview.
// Hold right click to look around, WASD to move, space and ctrl for up and down,
// shift to go fast and the scroll wheel to change the normal speed.
public partial class CameraControl : Camera3D
{
	[Export] public float MoveSpeed = 5.0f;
	[Export] public float FastSpeed = 15.0f;
	[Export] public float MouseSensitivity = 0.003f;

	private bool _mouseCaptured = false;

	public override void _Ready()
	{
		Current = true;
	}

	public override void _UnhandledInput(InputEvent @event)
	{
		if (@event is InputEventMouseButton mouseButton)
		{
			if (mouseButton.ButtonIndex == MouseButton.Right)
			{
				_mouseCaptured = mouseButton.Pressed;

				Input.MouseMode = _mouseCaptured
					? Input.MouseModeEnum.Captured
					: Input.MouseModeEnum.Visible;
			}

			if (mouseButton.Pressed)
			{
				if (mouseButton.ButtonIndex == MouseButton.WheelUp)
					MoveSpeed *= 1.2f;

				if (mouseButton.ButtonIndex == MouseButton.WheelDown)
					MoveSpeed /= 1.2f;
			}
		}

		if (@event is InputEventKey key && key.Pressed)
		{
			if (key.Keycode == Key.Escape)
			{
				_mouseCaptured = false;
				Input.MouseMode = Input.MouseModeEnum.Visible;
			}
		}

		if (@event is InputEventMouseMotion motion && _mouseCaptured)
		{
			RotateY(-motion.Relative.X * MouseSensitivity);

			RotateObjectLocal(
				Vector3.Right,
				-motion.Relative.Y * MouseSensitivity
			);

			Vector3 rotation = Rotation;
			rotation.X = Mathf.Clamp(
				rotation.X,
				Mathf.DegToRad(-89),
				Mathf.DegToRad(89)
			);
			Rotation = rotation;
		}
	}

	public override void _Process(double delta)
	{
		float speed = Input.IsKeyPressed(Key.Shift)
			? FastSpeed
			: MoveSpeed;

		Vector3 direction = Vector3.Zero;

		if (Input.IsKeyPressed(Key.W))
			direction -= GlobalBasis.Z;

		if (Input.IsKeyPressed(Key.S))
			direction += GlobalBasis.Z;

		if (Input.IsKeyPressed(Key.A))
			direction -= GlobalBasis.X;

		if (Input.IsKeyPressed(Key.D))
			direction += GlobalBasis.X;

		if (Input.IsKeyPressed(Key.Space))
			direction += Vector3.Up;

		if (Input.IsKeyPressed(Key.Ctrl))
			direction -= Vector3.Up;

		if (direction != Vector3.Zero)
		{
			GlobalPosition += direction.Normalized()
				* speed * (float)delta;
		}
	}
}
