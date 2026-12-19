// The in-game enum lives in the global namespace. NativeAbi verifies the
// exact enum identity and underlying type before reading the serialized field.
internal enum RizlineUIAction : int
{
    None = 0,
    Confirm = 1,
    Left = 3,
    Right = 4,
    Up = 5,
    Down = 6,
    AddFavorite = 17
}
