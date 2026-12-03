// Owned offline fixture. The real register return is selectable by the test.
typedef void (__cdecl *borrow_boundary)(void *, void *, void *);
static borrow_boundary observed_boundary;

__declspec(dllexport) void __cdecl ConfigureBorrowBoundary(borrow_boundary boundary)
{
    observed_boundary = boundary;
}

__declspec(dllexport) void *__cdecl BorrowChild(void *pool, void *parent, void *method)
{
    if (observed_boundary) observed_boundary(pool, parent, method);
    return parent;
}
