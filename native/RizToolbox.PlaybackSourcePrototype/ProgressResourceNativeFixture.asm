option casemap:none
EXTERN ResourceBarrierOriginal:PROC
EXTERN ResourceResolveReference:PROC
EXTERN ResourceSetClipEntry:QWORD
EXTERN ResourceEnginePitchEntry:QWORD
EXTERN ResourceResumeEntry:QWORD
EXTERN ResourceClipMode:DWORD
PUBLIC ResourceClipLeaf, ResourceSetClipTarget, ResourceStartOriginal, ResourceClipReturned
PUBLIC ResourceLowerPitchTarget, ResourceEnginePitchTarget, ResourceEnginePitchReturned
PUBLIC ResourceScheduledOriginal, ResourceScheduledEngineReturned
PUBLIC ResourceResumeSite, ResourceResumeTarget, ResourceResumeReturned
.code
ALIGN 16
; Exact owned 13-byte +30 store, +8 E9 GC-barrier-shaped continuation.
ResourceClipLeaf PROC
    mov qword ptr [rcx+30h],rdx
    add rcx,30h
    jmp ResourceBarrierOriginal
ResourceClipLeaf ENDP
ALIGN 16
ResourceSetClipTarget PROC
    jmp qword ptr [ResourceSetClipEntry]
ResourceSetClipTarget ENDP
ALIGN 16
ResourceLowerPitchTarget PROC FRAME
    sub rsp,28h
    .allocstack 28h
    .endprolog
    call ResourceEnginePitchTarget
ResourceEnginePitchReturned LABEL BYTE
    add rsp,28h
    ret
ResourceLowerPitchTarget ENDP
ALIGN 16
ResourceEnginePitchTarget PROC
    jmp qword ptr [ResourceEnginePitchEntry]
ResourceEnginePitchTarget ENDP
ALIGN 16
ResourceScheduledOriginal PROC FRAME
    sub rsp,28h
    .allocstack 28h
    .endprolog
    mov rcx,qword ptr [rcx+10h]
    mov eax,3f800000h
    movd xmm1,eax
    call ResourceEnginePitchTarget
ResourceScheduledEngineReturned LABEL BYTE
    add rsp,28h
    ret
ResourceScheduledOriginal ENDP
ALIGN 16
ResourceResumeTarget PROC
    jmp qword ptr [ResourceResumeEntry]
ResourceResumeTarget ENDP
ALIGN 16
ResourceResumeSite PROC FRAME
    sub rsp,28h
    .allocstack 28h
    .endprolog
    call ResourceResumeTarget
ResourceResumeReturned LABEL BYTE
    add rsp,28h
    ret
ResourceResumeSite ENDP
ALIGN 16
ResourceStartOriginal PROC FRAME
    push rbx
    .pushreg rbx
    sub rsp,20h
    .allocstack 20h
    .endprolog
    mov rbx,rcx
    cmp dword ptr [rbx+10h],0
    jne resource_final
    mov dword ptr [rbx+10h],1
    mov eax,1
    jmp short resource_done
resource_final:
    mov dword ptr [rbx+10h],-1
    cmp dword ptr [ResourceClipMode],1
    je short resource_final_return
    mov rcx,qword ptr [rbx+20h]
    mov rcx,qword ptr [rcx+30h]
    call ResourceResolveReference
    mov rdx,rax
    mov rcx,qword ptr [rbx+20h]
    mov rcx,qword ptr [rcx+28h]
    xor r8d,r8d
    cmp dword ptr [ResourceClipMode],2
    je short resource_wrong_caller
    call ResourceSetClipTarget
ResourceClipReturned LABEL BYTE
    jmp short resource_final_return
resource_wrong_caller:
    call ResourceSetClipTarget
resource_final_return:
    xor eax,eax
resource_done:
    add rsp,20h
    pop rbx
    ret
ResourceStartOriginal ENDP
END
