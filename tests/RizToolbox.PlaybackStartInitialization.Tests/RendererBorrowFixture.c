// Owned offline fixture. The real register return is selectable by the test.
#ifdef _MSC_VER
#include <intrin.h>
#pragma intrinsic(_ReturnAddress)
#define NOINLINE __declspec(noinline)
#define RETURN_ADDRESS() _ReturnAddress()
#else
#define NOINLINE __attribute__((noinline))
#define RETURN_ADDRESS() __builtin_return_address(0)
#endif
typedef void (__cdecl *borrow_boundary)(void *, void *, void *);
static borrow_boundary observed_boundary;
static void *provided_child;

__declspec(dllexport) void __cdecl ConfigureBorrowBoundary(borrow_boundary boundary)
{
    observed_boundary = boundary;
}

__declspec(dllexport) void __cdecl ConfigureBorrowResult(void *child)
{
    provided_child = child;
}

__declspec(dllexport) void *__cdecl BorrowChild(void *pool, void *parent, void *method)
{
    if (observed_boundary) observed_boundary(pool, parent, method);
    return provided_child ? provided_child : parent;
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

__declspec(dllexport) NOINLINE void __cdecl InvokeCompletion(void *event, void *method)
{
    completion_caller = RETURN_ADDRESS();
    if (observed_completion) observed_completion(event, method);
}

__declspec(dllexport) void __cdecl PlayCompletion(void *event, void *method)
{
    InvokeCompletion(event, method);
    completion_exits += 1;
}

__declspec(dllexport) NOINLINE void __cdecl ExecuteCompletion(void *event, void *method)
{
    InvokeCompletion(event, method);
    completion_exits += 2;
}

static completion_body appear_body;
static volatile unsigned appear_exits;

__declspec(dllexport) void __cdecl ConfigureAppearBody(completion_body body)
{
    appear_body = body;
}

__declspec(dllexport) void __cdecl AppearOwned(void *note, void *method)
{
    if (appear_body) appear_body(note, method);
    ++appear_exits;
}
