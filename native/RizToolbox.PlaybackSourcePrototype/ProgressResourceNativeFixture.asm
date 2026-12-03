option casemap:none
EXTERN ResourceBarrierOriginal:PROC
EXTERN ResourceResolveReference:PROC
EXTERN ResourceSetClipEntry:QWORD
EXTERN ResourceEnginePitchEntry:QWORD
EXTERN ResourceResumeEntry:QWORD
EXTERN ResourceResumeProgress:QWORD
EXTERN ResourceStopEntry:QWORD
EXTERN ResourceTimeEntry:QWORD
EXTERN ResourcePitchEntry:QWORD
EXTERN ResourceLowerTimeEntry:QWORD
EXTERN ResourceLowerPitchEntry:QWORD
EXTERN ResourceScheduleEntry:QWORD
EXTERN ResourceResumeLeafMode:DWORD
EXTERN ResourceResumePitchBits:DWORD
EXTERN ResourceClipMode:DWORD
PUBLIC ResourceClipLeaf, ResourceSetClipTarget, ResourceStartOriginal, ResourceClipReturned
PUBLIC ResourceLowerPitchTarget, ResourceEnginePitchTarget, ResourceEnginePitchReturned
PUBLIC ResourceScheduledOriginal, ResourceScheduledEngineReturned
PUBLIC ResourceResumeSite, ResourceResumeTarget, ResourceResumeReturned
PUBLIC ResourceResumeLeavesOriginal, ResourceStopTarget, ResourceTimeTarget, ResourcePitchTarget, ResourceScheduleTarget
PUBLIC ResourceStopReturned, ResourceTimeReturned, ResourcePitchReturned, ResourceScheduleReturned
PUBLIC ResourceTimeOriginal, ResourcePitchOriginal, ResourceLowerPitchThunk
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
ResourceLowerPitchThunk PROC
    jmp qword ptr [ResourceLowerPitchEntry]
ResourceLowerPitchThunk ENDP
ResourceLowerPitchTarget PROC FRAME
    sub rsp,28h
    .allocstack 28h
    .endprolog
    mov rcx,qword ptr [rcx+10h]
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
    push rbx
    .pushreg rbx
    sub rsp,20h
    .allocstack 20h
    .endprolog
    mov rbx,qword ptr [ResourceResumeProgress]
    call ResourceResumeTarget
ResourceResumeReturned LABEL BYTE
    add rsp,20h
    pop rbx
    ret
ResourceResumeSite ENDP
ResourceStopTarget PROC
    jmp qword ptr [ResourceStopEntry]
ResourceStopTarget ENDP
ResourceTimeTarget PROC
    jmp qword ptr [ResourceTimeEntry]
ResourceTimeTarget ENDP
ResourcePitchTarget PROC
    jmp qword ptr [ResourcePitchEntry]
ResourcePitchTarget ENDP
ResourceScheduleTarget PROC
    jmp qword ptr [ResourceScheduleEntry]
ResourceScheduleTarget ENDP
ResourceTimeOriginal PROC
    jmp qword ptr [ResourceLowerTimeEntry]
ResourceTimeOriginal ENDP
ResourcePitchOriginal PROC
    jmp qword ptr [ResourceLowerPitchEntry]
ResourcePitchOriginal ENDP
ALIGN 16
ResourceResumeLeavesOriginal PROC FRAME
    push rbx
    .pushreg rbx
    sub rsp,20h
    .allocstack 20h
    .endprolog
    mov rbx,qword ptr [rcx+10h]
    mov rcx,rbx
    xor edx,edx
    cmp dword ptr [ResourceResumeLeafMode],1
    je alternate_stop
    call ResourceStopTarget
ResourceStopReturned LABEL BYTE
    jmp short after_stop
alternate_stop:
    call ResourceStopTarget
after_stop:
    mov rcx,rbx
    xor r8d,r8d
    mov eax,40500000h
    movd xmm1,eax
    call ResourceTimeTarget
ResourceTimeReturned LABEL BYTE
    mov rcx,rbx
    xor r8d,r8d
    movd xmm1,dword ptr [ResourceResumePitchBits]
    call ResourcePitchTarget
ResourcePitchReturned LABEL BYTE
    mov rcx,rbx
    xor r8d,r8d
    mov rax,4058200000000000h
    movq xmm1,rax
    call ResourceScheduleTarget
ResourceScheduleReturned LABEL BYTE
    add rsp,20h
    pop rbx
    ret
ResourceResumeLeavesOriginal ENDP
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
