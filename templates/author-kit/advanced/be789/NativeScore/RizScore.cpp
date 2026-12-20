// Pure arithmetic. No game objects, callbacks, or score writes.
extern "C" __declspec(dllexport) long long PointsToGoal(long long score, long long goal) noexcept
{
    if (score < 0 || goal < 0) return -1;
    return score < goal ? goal - score : 0;
}
