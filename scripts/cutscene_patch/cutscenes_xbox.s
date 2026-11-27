# The recorded cutscenes' fixes TT Lab patches into the Xbox releases' default.xbe when a build has CutScene\*.cts files
# (scripts/cutscene_patch/make_xbox_cutscene_patch.py assembles it for Xbox PAL and NTSC into TT Lab.Core/Tools/Xbox/XboxCutscenePatch.json),
# the same fixes as cutscenes.s's for the PS2 releases, in x86. The Xbox's compiler inlined some of what the PS2's calls
# (StopCutsceneMusic, DestroyCutscene in StopCutscene, UpdateReadyCutscene, which does nothing), so a few sites are in the middle of
# functions. Calls are MSVC's: thiscall (the object in ecx, arguments on the stack the callee pops) for the controller's functions, cdecl
# for the music's; eax, ecx and edx are the callee's, ebx, esi, edi and ebp the caller's.
#
# QueueObjectVideo's word (180): without bit 24 it's the cutscene's number, track 1, faded at the end (retail). With it, bits 0-9
# are the number, 10-19 the music track, 20 no music, 21 the track loops, 22 it plays on after the end (23, the level music paused,
# isn't made: the game's music players can't pause a slot).
#
# Fixed on the way: 181 tried again every frame until the part is read and the music is prepared; the context slot stopped before
# the request; a request no player took starts the cutscene silent; DISC ERROR only counts frames a playing cutscene's next part is
# late; a part being read is never freed (stopped, ended or reset meanwhile, its reader frees it); CancelVideo stops a cutscene at once,
# its characters given back; a second 180 or a QueueVideo during a cutscene ends it first; pausing during the first part's read leaves it
# Ready when the game resumes. No cutscene is ever skippable.
#
# Kept where retail never reads: the controller's 0x1514 (a pointer nothing sets, which StopCutscene destroyed when set) holds the
# word's bits 20-24, a part's byte 0xD (the padding after its counts) is set while a reader writes it.
#
# The symbols are the release's (the generator's --defsym), G_MUSIC is the music's pointer.

    .intel_syntax noprefix
    .code32

    # The video controller
    .equ BITS, 0x4
    .equ STATE, 0x8
    .equ PAUSED_STATE, 0xC
    .equ WAITED, 0x10
    .equ OBJECT, 0x14
    .equ INSTANCE, 0x18
    .equ ORIGIN, 0x20
    .equ CHUNK, 0x60
    .equ CURRENT_PART, 0x1500
    .equ READ_PART, 0x1504
    .equ CUTSCENE, 0x1508
    .equ UNUSED_PART, 0x150C
    .equ NEXT_PART, 0x1510
    .equ SETTINGS, 0x1514
    # Its bits
    .equ RELATIVE, 0x2
    .equ NEXT_PART_READ, 0x80
    .equ FIRST_PART_READ, 0x100
    .equ WAITING_FOR_MUSIC, 0x200
    .equ STOPPED, 0x400
    .equ MUSIC_ONLY, 0x1000
    # Cleared by a queue (next part read, first part read, waiting, stopped, music only) and by an end (bits 7-13)
    .equ QUEUE_CLEARS, 0x1780
    .equ END_CLEARS, 0x3F80
    # Its states
    .equ QUEUED, 1
    .equ READY, 2
    .equ PLAYING, 3
    .equ PAUSED, 4
    # A part: being read, a reader writes it
    .equ READING, 0xD
    .equ CUTSCENE_SIZE, 0x68
    # A reader: its controller and part
    .equ READER_CONTROLLER, 0x4
    .equ READER_CUTSCENE, 0x10
    # An instance's place and chunk
    .equ INSTANCE_PLACE, 0x18
    .equ INSTANCE_CHUNK, 0xB0
    # The music: the context slot's prepared and playing player, a player's stream (its stop the stream's seventh method, stdcall)
    # and its state (bits 1-5)
    .equ CONTEXT_PREPARED, 0x4
    .equ CONTEXT_PLAYING, 0x14
    .equ PLAYER_STREAM, 0x34
    .equ STREAM_STOP, 0x18
    .equ PLAYER_STOPPED, 0xFFFFFFC1
    # The word's settings: bits 20-24, no music (20), the track loops (21), plays on (22), TT Lab's (24)
    .equ SETTINGS_MASK, 0x01F00000
    .equ TT_LAB, 0x01000000
    .equ NO_MUSIC, 0x00100000
    .equ NOT_FADED, 0x00500000
    # A music request: the track (bits 0-15), the movie group (3 in bits 16-18), loops (bit 20)
    .equ MOVIE_GROUP, 0x30000
    .equ REQUEST_LOOPS, 0x100000
    .equ ONE, 0x3F800000

    .section .cave, "ax"

# QueueObjectMovie(controller, object, instance, word): the part's read queued, the music asked for. Returns 1
    .globl CutsceneQueue
CutsceneQueue:
    push ebx
    push esi
    push edi
    push ebp
    sub esp, 0x10
    mov esi, ecx
    call EndRunning
    # The arguments past the request, the four saved and the return address
    mov ebx, [esp + 0x2C]
    mov ebp, 1
    xor eax, eax
    test ebx, TT_LAB
    jz 1f
    mov eax, ebx
    and eax, SETTINGS_MASK
    mov ebp, ebx
    shr ebp, 10
    and ebp, 0x3FF
    and ebx, 0x3FF
1:  mov [esi + SETTINGS], eax
    mov dword ptr [esi + READ_PART], 0
    mov dword ptr [esi + CURRENT_PART], -1
    mov eax, [esp + 0x24]
    mov [esi + OBJECT], eax
    mov edx, [esp + 0x28]
    mov [esi + INSTANCE], edx
    mov edi, [edx + INSTANCE_PLACE]
    mov ecx, edi
    call RotateAndTranslate
    movups xmm0, [edi]
    movups [esi + ORIGIN], xmm0
    movups xmm0, [edi + 0x10]
    movups [esi + ORIGIN + 0x10], xmm0
    movups xmm0, [edi + 0x20]
    movups [esi + ORIGIN + 0x20], xmm0
    movups xmm0, [edi + 0x30]
    movups [esi + ORIGIN + 0x30], xmm0
    or dword ptr [esi + BITS], RELATIVE
    mov edx, [esp + 0x28]
    mov eax, [edx + INSTANCE_CHUNK]
    mov [esi + CHUNK], eax
    push CUTSCENE_SIZE
    call MemoryAllocate
    add esp, 4
    test eax, eax
    jz 2f
    mov ecx, eax
    call ConstructCutscene
2:  mov [esi + CUTSCENE], eax
    push dword ptr [esi + READ_PART]
    push ebx
    push eax
    mov ecx, esi
    call LoadCutscenePart
    and dword ptr [esi + BITS], ~QUEUE_CLEARS
    mov dword ptr [esi + STATE], QUEUED
    test dword ptr [esi + SETTINGS], NO_MUSIC
    jnz 3f
    # The context slot's player stopped first: a request of the track it holds only faded it
    call StopContextSlot
    mov eax, ebp
    or eax, MOVIE_GROUP
    mov edx, [esi + SETTINGS]
    shr edx, 1
    and edx, REQUEST_LOOPS
    or eax, edx
    mov [esp], eax
    mov dword ptr [esp + 4], ONE
    mov dword ptr [esp + 8], ONE
    mov dword ptr [esp + 0xC], 0
    mov eax, esp
    push eax
    push 1
    call PlayMusicRequest
    add esp, 8
    test al, al
    jnz 3f
    # No player took it: the cutscene starts silent
    or dword ptr [esi + SETTINGS], NO_MUSIC
3:  mov al, 1
    add esp, 0x10
    pop ebp
    pop edi
    pop esi
    pop ebx
    ret 0xC

# The cutscene (or music) queued, read, playing or paused ended before another is queued (controller)
EndRunning:
    mov eax, [ecx + STATE]
    dec eax
    cmp eax, PAUSED
    jb EndCutscene
    ret

# A cutscene ended at once (controller): its characters given back while it played, everything let go of (a part being read by its
# read), its music faded unless it plays on, nothing queued
EndCutscene:
    push esi
    mov esi, ecx
    mov eax, [esi + STATE]
    cmp eax, PAUSED
    jne 1f
    mov eax, [esi + PAUSED_STATE]
1:  cmp eax, PLAYING
    jne 2f
    test dword ptr [esi + BITS], MUSIC_ONLY
    jnz 2f
    cmp dword ptr [esi + CUTSCENE], 0
    je 2f
    mov ecx, esi
    call GiveBackInstances
2:  mov ecx, esi
    call StopCutscene
    and dword ptr [esi + BITS], ~END_CLEARS
    xor eax, eax
    mov [esi + STATE], eax
    mov [esi + PAUSED_STATE], eax
    mov [esi + READ_PART], eax
    mov dword ptr [esi + CURRENT_PART], -1
    pop esi
    ret

# The context slot's player stopped the way PlayMusicRequest stops it for a new track, and the slot emptied
StopContextSlot:
    mov edx, dword ptr [G_MUSIC]
    mov eax, [edx + CONTEXT_PREPARED]
    test eax, eax
    jnz 1f
    mov eax, [edx + CONTEXT_PLAYING]
    test eax, eax
    jz 3f
1:  xor ecx, ecx
    mov [edx + CONTEXT_PREPARED], ecx
    mov [edx + CONTEXT_PLAYING], ecx
    push esi
    mov esi, eax
    mov eax, [esi + PLAYER_STREAM]
    test eax, eax
    jz 2f
    mov ecx, [eax]
    push eax
    call [ecx + STREAM_STOP]
2:  and dword ptr [esi], PLAYER_STOPPED
    pop esi
3:  ret

# QueueMovie(controller, track, clock, loops), music only: what plays ended first, then retail's
CutsceneQueueMusic:
    mov eax, [ecx + STATE]
    dec eax
    cmp eax, PAUSED
    jae 1f
    push ecx
    call EndCutscene
    pop ecx
1:  mov dword ptr [ecx + SETTINGS], 0
    # QueueMovie's first two instructions
    sub esp, 0x10
    mov eax, [esp]
    jmp QueueMovie + 6

# StopScriptMovie(controller), CancelVideo (182): a cutscene queued, read, playing or paused ended at once; music only, or nothing
# running, as retail (stopped, faded)
CutsceneCancel:
    mov eax, [ecx + BITS]
    test eax, MUSIC_ONLY
    jnz 1f
    mov edx, [ecx + STATE]
    dec edx
    cmp edx, PAUSED
    jb EndCutscene
1:  or eax, STOPPED
    mov [ecx + BITS], eax
    mov dword ptr [ecx + WAITED], 0

# StopCutsceneMusic (controller): the context slot faded out, not when the cutscene has no music or its music plays on
CutsceneStopMusic:
    test dword ptr [ecx + SETTINGS], NOT_FADED
    jnz 1f
    push 0
    push 1
    call FadeOutMusicSlot
    add esp, 8
1:  ret

# StartReadCutscene's music (controller): prepared (always without music) and played
CutsceneMusicReady:
    test dword ptr [ecx + SETTINGS], NO_MUSIC
    jnz 1f
    push 1
    call MusicSlotPrepared
    add esp, 4
    ret
1:  mov al, 1
    ret

CutscenePlayMusic:
    test dword ptr [ecx + SETTINGS], NO_MUSIC
    jnz 1f
    push 0
    push ONE
    push ONE
    push 1
    call PlayPreparedMusic
    add esp, 0x10
1:  ret

# UpdateReadyCutscene (controller), Update's state 2: a 181 waiting tried again every frame
CutsceneRetryStart:
    test dword ptr [ecx + BITS], WAITING_FOR_MUSIC
    jz 1f
    push esi
    mov esi, ecx
    mov ecx, [esi + INSTANCE]
    call GetContextClock
    push eax
    mov ecx, esi
    call StartReadCutscene
    pop esi
1:  ret

# LoadCutscenePart(controller, part, number, part number): the part marked as read until its reader's done
CutsceneLoadPart:
    mov eax, [esp + 4]
    test eax, eax
    jz 1f
    mov byte ptr [eax + READING], 1
    # LoadCutscenePart's first three instructions
1:  sub esp, 0xC
    push ebx
    mov ebx, [esp + 0x18]
    jmp LoadCutscenePart + 8

# The reader's Read(reader, data, size, readers): read and handed to the controller while the controller has the part, else let go of
CutsceneReadPart:
    push ecx
    call ReaderDone
    pop ecx
    test al, al
    jnz 1f
    ret 0xC
    # Read's first two instructions
1:  mov eax, [esp + 8]
    sub esp, 0x14
    jmp CutsceneReaderRead + 7

# The reader's Missing(reader, data, size, readers): its part not read, let go of when the controller doesn't have it any more
CutscenePartMissing:
    call ReaderDone
    ret 0xC

# A part's reader done with it (reader): whether the controller still has it, else it's let go of here
ReaderDone:
    mov edx, [ecx + READER_CUTSCENE]
    mov eax, [ecx + READER_CONTROLLER]
    mov byte ptr [edx + READING], 0
    cmp edx, [eax + CUTSCENE]
    je 1f
    cmp edx, [eax + NEXT_PART]
    je 1f
    push esi
    mov esi, edx
    mov ecx, esi
    call DestroyCutscene
    push esi
    call MemoryFree
    add esp, 4
    pop esi
    xor al, al
    ret
1:  mov al, 1
    ret

# CutscenePartRead(controller, part): the first part Ready (the state a pause resumes in while paused) and a 181 waiting tried, the next
# part marked read
CutscenePartRead2:
    mov edx, [esp + 4]
    cmp edx, [ecx + CUTSCENE]
    jne 2f
    or dword ptr [ecx + BITS], FIRST_PART_READ
    mov dword ptr [ecx + WAITED], 0
    cmp dword ptr [ecx + STATE], PAUSED
    jne 1f
    mov dword ptr [ecx + PAUSED_STATE], READY
    ret 4
1:  mov dword ptr [ecx + STATE], READY
    call CutsceneRetryStart
    ret 4
2:  cmp edx, [ecx + NEXT_PART]
    jne 3f
    mov dword ptr [ecx + WAITED], 0
    or dword ptr [ecx + BITS], NEXT_PART_READ
3:  ret 4

# StopCutscene's parts (the controller in edi): ebp the part, ZF set when there's none to destroy, a part being read left to its reader
HeldCutscene:
    lea eax, [edi + CUTSCENE]
    jmp Held

HeldNextPart:
    lea eax, [edi + NEXT_PART]
    jmp Held

HeldUnusedPart:
    lea eax, [edi + UNUSED_PART]

Held:
    mov ebp, [eax]
    test ebp, ebp
    jz 1f
    cmp byte ptr [ebp + READING], 0
    je 2f
    mov dword ptr [eax], 0
    xor eax, eax
1:  ret
2:  test ebp, ebp
    ret

# The sites, each named by the function it's in and its offset there (hex); UpdateTable is data, Update's table of jumps by state

    .section .site.QueueObjectMovie.0, "ax"
    jmp CutsceneQueue
    nop
    nop

    .section .site.QueueMovie.0, "ax"
    jmp CutsceneQueueMusic
    nop

    .section .site.StopScriptMovie.0, "ax"
    jmp CutsceneCancel
    nop
    nop

    .section .site.LoadCutscenePart.0, "ax"
    jmp CutsceneLoadPart
    nop
    nop
    nop

    .section .site.CutscenePartRead.0, "ax"
    jmp CutscenePartRead2
    nop
    nop

    .section .site.CutsceneReaderRead.0, "ax"
    jmp CutsceneReadPart
    nop
    nop

    # Missing is a ret and padding
    .section .site.CutsceneReaderMissing.0, "ax"
    jmp CutscenePartMissing

    # Update's state 2 (Ready) did nothing
    .section .site.UpdateTable.8, "a"
    .long CutsceneRetryStart

    # StartReadCutscene: the music's check and play by the settings, no frames waited counted, never skippable
    .section .site.StartReadCutscene.f, "ax"
    mov ecx, esi
    call CutsceneMusicReady
    nop
    nop
    nop

    .section .site.StartReadCutscene.73, "ax"
    mov ecx, esi
    call CutscenePlayMusic
    .fill 14, 1, 0x90

    .section .site.StartReadCutscene.98, "ax"
    xor eax, eax
    nop
    nop
    nop

    .section .site.StartReadCutscene.c8, "ax"
    nop

    .section .site.StartReadCutscene.e1, "ax"
    nop
    nop
    nop

    # StopCutscene: 0x1514 is the settings, never destroyed; the parts dropped through Held; the music by the settings
    .section .site.StopCutscene.161, "ax"
    # jmp short past the 0x10 bytes it starts
    .byte 0xEB, 0x0E
    .fill 14, 1, 0x90

    .section .site.StopCutscene.171, "ax"
    call HeldCutscene
    je StopCutscene + 0x295
    nop
    nop
    nop

    .section .site.StopCutscene.295, "ax"
    call HeldNextPart
    je StopCutscene + 0x3A5
    nop
    nop
    nop

    .section .site.StopCutscene.3a5, "ax"
    call HeldUnusedPart
    je StopCutscene + 0x4B5
    nop
    nop
    nop

    .section .site.StopCutscene.4b5, "ax"
    mov ecx, edi
    call CutsceneStopMusic
    nop
    nop
    nop
    nop
