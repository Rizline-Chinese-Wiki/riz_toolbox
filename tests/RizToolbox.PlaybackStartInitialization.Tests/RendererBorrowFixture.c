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

typedef void (__cdecl *completion_body)(void *, void *);
static completion_body observed_completion;
static void *volatile completion_caller;
static volatile unsigned completion_exits;

__declspec(dllexport) void __cdecl ConfigureCompletionBody(completion_body body)
{
    observed_completion = body;
}

__declspec(dllexport) void * __cdecl LastCompletionCaller(void)
{
    return completion_caller;
}

__declspec(dllexport) __attribute__((noinline)) void __cdecl InvokeCompletion(void *event, void *method)
{
    completion_caller = __builtin_return_address(0);
    if (observed_completion) observed_completion(event, method);
}

__declspec(dllexport) void __cdecl PlayCompletion(void *event, void *method)
{
    InvokeCompletion(event, method);
    completion_exits += 1;
}

__declspec(dllexport) void __cdecl ExecuteCompletion(void *event, void *method)
{
    InvokeCompletion(event, method);
    completion_exits += 2;
}
