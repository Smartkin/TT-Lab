# The recorded cutscenes' fixes TT Lab patches into the PS2 releases' executables when a build has CutScene\*.cts files
# (scripts/cutscene_patch/make_cutscene_patch.py assembles it for PAL 1.01 and NTSC 2.00 into
# TT Lab.Core/Tools/Pcsx2/CutscenePatch.json; NTSC 1.00 plays no cutscenes, its game stops once a cutscene's camera is shown).
# The decomp's tt-lab branch has the same in C++ (TT_LAB_CUTSCENES).
#
# QueueObjectVideo's word (180): without bit 24 it's the cutscene's number, track 1, faded at the end (retail). With it, bits 0-9
# are the number, 10-19 the music track, 20 no music, 21 the track loops, 22 it plays on after the end, 23 the level music paused
# (left out: the game's music players can't pause a slot, only fade it out and start its track again from the start).
#
# Fixed on the way: 181 tried again every frame until the part is read and the music is prepared; the context slot stopped before
# the request (holding the track already, the request only faded it to full volume and the cutscene never started); a request no
# player took starts the cutscene silent; DISC ERROR only counts frames a playing cutscene's next part is late; a part being read
# is never freed (stopped, ended or reset meanwhile, its read frees it); CancelVideo stops a cutscene at once, its characters given
# back (a multi-part one's next part only threw the part away); a second 180 or a QueueVideo during a cutscene ends it first;
# pausing during the first part's read leaves it Ready when the game resumes. No cutscene is ever skippable.
#
# Kept where retail never reads: the controller's 0x1514 (a pointer nothing sets, which StopCutscene destroyed when set) holds the
# word's bits 20-24, a part's byte 0xD (the padding after its counts) is set while a reader writes it.
#
# The symbols are the release's (the generator's --defsym), MUSIC_GP is g_Music's offset from $gp.

    .set noreorder
    .set noat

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
    .equ INSTANCE_PLACE, 0x8
    .equ INSTANCE_CHUNK, 0xA0
    # The music: the context slot's prepared and playing player
    .equ CONTEXT_PREPARED, 0x4
    .equ CONTEXT_PLAYING, 0x14
    # The word's settings: bits 20-24 in the upper half, no music (20), the track loops (21), plays on (22), TT Lab's (24)
    .equ SETTINGS_HI, 0x01F0
    .equ TT_LAB_HI, 0x0100
    .equ NO_MUSIC_HI, 0x0010
    .equ NOT_FADED_HI, 0x0050
    # A music request: the track (bits 0-15), the movie group (3 in bits 16-18), loops (bit 20)
    .equ MOVIE_GROUP_HI, 0x3
    .equ REQUEST_LOOPS_HI, 0x10
    .equ ONE_HI, 0x3F80

    .section .cave, "ax"

# QueueObjectMovie(controller, object, instance, word): the part's read queued, the music asked for. Returns 1
    .globl CutsceneQueue
CutsceneQueue:
    addiu   $sp, $sp, -0x40
    sd      $s0, 0x0($sp)
    sd      $s1, 0x8($sp)
    sd      $s2, 0x10($sp)
    sd      $s3, 0x18($sp)
    sd      $ra, 0x20($sp)
    daddu   $s0, $a0, $zero
    daddu   $s1, $a1, $zero
    daddu   $s2, $a2, $zero
    daddu   $s3, $a3, $zero
    jal     EndRunning
    daddu   $a0, $s0, $zero
    lui     $v0, TT_LAB_HI
    and     $v0, $s3, $v0
    bnez    $v0, 1f
    lui     $v1, SETTINGS_HI
    # Retail's: the whole word is the number, track 1
    sw      $zero, SETTINGS($s0)
    addiu   $v0, $zero, 1
    b       2f
    sw      $v0, 0x28($sp)
1:  and     $v1, $s3, $v1
    sw      $v1, SETTINGS($s0)
    srl     $v0, $s3, 10
    andi    $v0, $v0, 0x3FF
    sw      $v0, 0x28($sp)
    andi    $s3, $s3, 0x3FF
2:  sw      $s1, OBJECT($s0)
    addiu   $v0, $zero, -1
    sw      $v0, CURRENT_PART($s0)
    sw      $s2, INSTANCE($s0)
    sw      $zero, READ_PART($s0)
    lw      $s1, INSTANCE_PLACE($s2)
    jal     RotateAndTranslate
    daddu   $a0, $s1, $zero
    lq      $v0, 0x0($s1)
    sq      $v0, ORIGIN($s0)
    lq      $v0, 0x10($s1)
    sq      $v0, ORIGIN + 0x10($s0)
    lq      $v0, 0x20($s1)
    sq      $v0, ORIGIN + 0x20($s0)
    lq      $v0, 0x30($s1)
    sq      $v0, ORIGIN + 0x30($s0)
    lw      $v0, BITS($s0)
    ori     $v0, $v0, RELATIVE
    sw      $v0, BITS($s0)
    lw      $v0, INSTANCE_CHUNK($s2)
    sw      $v0, CHUNK($s0)
    jal     MemoryAllocate
    addiu   $a0, $zero, CUTSCENE_SIZE
    jal     ConstructCutscene
    daddu   $a0, $v0, $zero
    sw      $v0, CUTSCENE($s0)
    daddu   $a0, $s0, $zero
    daddu   $a1, $v0, $zero
    daddu   $a2, $s3, $zero
    jal     LoadCutscenePart
    daddu   $a3, $zero, $zero
    lw      $v0, BITS($s0)
    addiu   $v1, $zero, ~QUEUE_CLEARS
    and     $v0, $v0, $v1
    sw      $v0, BITS($s0)
    addiu   $v0, $zero, QUEUED
    sw      $v0, STATE($s0)
    lw      $v0, SETTINGS($s0)
    lui     $v1, NO_MUSIC_HI
    and     $v0, $v0, $v1
    bnez    $v0, 3f
    nop
    # The context slot's player stopped first: a request of the track it holds only faded it
    lw      $v0, MUSIC_GP($gp)
    lw      $a0, CONTEXT_PREPARED($v0)
    bnezl   $a0, 4f
    sw      $zero, CONTEXT_PREPARED($v0)
    lw      $a0, CONTEXT_PLAYING($v0)
4:  beqz    $a0, 5f
    sw      $zero, CONTEXT_PLAYING($v0)
    jal     StopMusic
    nop
5:  lw      $v0, 0x28($sp)
    lui     $v1, MOVIE_GROUP_HI
    or      $v0, $v0, $v1
    lw      $v1, SETTINGS($s0)
    srl     $v1, $v1, 1
    lui     $a0, REQUEST_LOOPS_HI
    and     $v1, $v1, $a0
    or      $v0, $v0, $v1
    sw      $v0, 0x30($sp)
    lui     $v1, ONE_HI
    sw      $v1, 0x34($sp)
    sw      $v1, 0x38($sp)
    sw      $zero, 0x3C($sp)
    addiu   $a0, $zero, 1
    jal     PlayMusicRequest
    addiu   $a1, $sp, 0x30
    bnez    $v0, 3f
    lw      $v1, SETTINGS($s0)
    # No player took it: the cutscene starts silent
    lui     $v0, NO_MUSIC_HI
    or      $v1, $v1, $v0
    sw      $v1, SETTINGS($s0)
3:  addiu   $v0, $zero, 1
    ld      $s0, 0x0($sp)
    ld      $s1, 0x8($sp)
    ld      $s2, 0x10($sp)
    ld      $s3, 0x18($sp)
    ld      $ra, 0x20($sp)
    jr      $ra
    addiu   $sp, $sp, 0x40

# The cutscene (or music) queued, read or playing ended before another is queued
EndRunning:
    lw      $v0, STATE($a0)
    addiu   $v0, $v0, -QUEUED
    sltiu   $v0, $v0, PAUSED
    bnez    $v0, EndCutscene
    nop
    jr      $ra
    nop

# A cutscene ended at once: its characters given back while it played, everything let go of (a part being read by its read), its
# music faded unless it plays on, nothing queued
EndCutscene:
    addiu   $sp, $sp, -0x10
    sd      $s0, 0x0($sp)
    sd      $ra, 0x8($sp)
    daddu   $s0, $a0, $zero
    lw      $v0, STATE($s0)
    addiu   $v1, $zero, PAUSED
    beql    $v0, $v1, 1f
    lw      $v0, PAUSED_STATE($s0)
1:  addiu   $v1, $zero, PLAYING
    bne     $v0, $v1, 2f
    lw      $v0, BITS($s0)
    andi    $v0, $v0, MUSIC_ONLY
    bnez    $v0, 2f
    lw      $v0, CUTSCENE($s0)
    beqz    $v0, 2f
    nop
    jal     GiveBackInstances
    daddu   $a0, $s0, $zero
2:  jal     StopCutscene
    daddu   $a0, $s0, $zero
    lw      $v0, BITS($s0)
    addiu   $v1, $zero, ~END_CLEARS
    and     $v0, $v0, $v1
    sw      $v0, BITS($s0)
    sw      $zero, STATE($s0)
    sw      $zero, PAUSED_STATE($s0)
    addiu   $v0, $zero, -1
    sw      $v0, CURRENT_PART($s0)
    sw      $zero, READ_PART($s0)
    ld      $s0, 0x0($sp)
    ld      $ra, 0x8($sp)
    jr      $ra
    addiu   $sp, $sp, 0x10

# QueueMovie(controller, track, clock, loops), music only: what plays ended first, then retail's
CutsceneQueueMusic:
    lw      $v0, STATE($a0)
    addiu   $v0, $v0, -QUEUED
    sltiu   $v0, $v0, PAUSED
    beqz    $v0, 1f
    nop
    addiu   $sp, $sp, -0x30
    sd      $a0, 0x0($sp)
    sd      $a1, 0x8($sp)
    sd      $a2, 0x10($sp)
    sd      $ra, 0x20($sp)
    jal     EndCutscene
    sd      $a3, 0x18($sp)
    ld      $a0, 0x0($sp)
    ld      $a1, 0x8($sp)
    ld      $a2, 0x10($sp)
    ld      $a3, 0x18($sp)
    ld      $ra, 0x20($sp)
    addiu   $sp, $sp, 0x30
1:  sw      $zero, SETTINGS($a0)
    # QueueMovie's first two instructions
    addiu   $sp, $sp, -0x30
    j       QueueMovie + 8
    lui     $v1, 0xFFF7

# StopScriptMovie(controller), CancelVideo (182): a cutscene queued, read, playing or paused ended at once; music only, or nothing
# running, as retail (stopped, faded)
CutsceneCancel:
    lw      $v0, BITS($a0)
    andi    $v1, $v0, MUSIC_ONLY
    bnez    $v1, 1f
    lw      $v1, STATE($a0)
    addiu   $v1, $v1, -QUEUED
    sltiu   $v1, $v1, PAUSED
    bnez    $v1, EndCutscene
    nop
1:  ori     $v0, $v0, STOPPED
    sw      $v0, BITS($a0)
    b       CutsceneStopMusic
    sw      $zero, WAITED($a0)

# StopCutsceneMusic(controller): the context slot faded out, not when the cutscene has no music or its music plays on
CutsceneStopMusic:
    lw      $v0, SETTINGS($a0)
    lui     $v1, NOT_FADED_HI
    and     $v0, $v0, $v1
    bnez    $v0, 1f
    mtc1    $zero, $f12
    j       FadeOutMusicSlot
    addiu   $a0, $zero, 1
1:  jr      $ra
    nop

# StartReadCutscene's music: prepared (always without music) and played
CutsceneMusicReady:
    lw      $v0, SETTINGS($a0)
    lui     $v1, NO_MUSIC_HI
    and     $v0, $v0, $v1
    bnez    $v0, 1f
    addiu   $a0, $zero, 1
    j       MusicSlotPrepared
    nop
1:  jr      $ra
    addiu   $v0, $zero, 1

CutscenePlayMusic:
    lw      $v0, SETTINGS($a0)
    lui     $v1, NO_MUSIC_HI
    and     $v0, $v0, $v1
    bnez    $v0, 1f
    addiu   $a0, $zero, 1
    j       PlayPreparedMusic
    nop
1:  jr      $ra
    nop

# UpdateReadyCutscene(controller): a 181 waiting tried again every frame
CutsceneRetryStart:
    lw      $v0, BITS($a0)
    andi    $v0, $v0, WAITING_FOR_MUSIC
    beqz    $v0, 1f
    nop
    addiu   $sp, $sp, -0x10
    sd      $s0, 0x0($sp)
    sd      $ra, 0x8($sp)
    daddu   $s0, $a0, $zero
    jal     GetContextClock
    lw      $a0, INSTANCE($a0)
    daddu   $a0, $s0, $zero
    jal     StartReadCutscene
    daddu   $a1, $v0, $zero
    ld      $s0, 0x0($sp)
    ld      $ra, 0x8($sp)
    addiu   $sp, $sp, 0x10
1:  jr      $ra
    nop

# LoadCutscenePart(controller, part, number, part number): the part marked as read until its reader's done
CutsceneLoadPart:
    addiu   $v0, $zero, 1
    sb      $v0, READING($a1)
    # LoadCutscenePart's first two instructions
    addiu   $sp, $sp, -0x60
    j       LoadCutscenePart + 8
    sd      $s1, 0x28($sp)

# A part's reader done (reader, stream): read and handed to the controller while the controller has it, else let go of unread
CutsceneReadPart:
    addiu   $sp, $sp, -0x20
    sd      $s0, 0x0($sp)
    sd      $s1, 0x8($sp)
    sd      $s2, 0x10($sp)
    sd      $ra, 0x18($sp)
    lw      $s0, READER_CUTSCENE($a0)
    lw      $s1, READER_CONTROLLER($a0)
    daddu   $s2, $a1, $zero
    sb      $zero, READING($s0)
    lw      $v0, CUTSCENE($s1)
    beq     $v0, $s0, 1f
    lw      $v0, NEXT_PART($s1)
    beq     $v0, $s0, 1f
    daddu   $a0, $s0, $zero
    jal     DestroyCutscene
    addiu   $a1, $zero, 3
    b       2f
    nop
1:  daddu   $a0, $s0, $zero
    jal     ReadCutscene
    daddu   $a1, $s2, $zero
    daddu   $a0, $s1, $zero
    jal     CutscenePartRead2
    daddu   $a1, $s0, $zero
2:  ld      $s0, 0x0($sp)
    ld      $s1, 0x8($sp)
    ld      $s2, 0x10($sp)
    ld      $ra, 0x18($sp)
    jr      $ra
    addiu   $sp, $sp, 0x20

# CutsceneReader::Missing(reader): its part not read, let go of when the controller doesn't have it any more
CutscenePartMissing:
    lw      $a1, READER_CUTSCENE($a0)
    lw      $v0, READER_CONTROLLER($a0)
    sb      $zero, READING($a1)
    lw      $v1, CUTSCENE($v0)
    beq     $v1, $a1, 1f
    lw      $v1, NEXT_PART($v0)
    beq     $v1, $a1, 1f
    daddu   $a0, $a1, $zero
    j       DestroyCutscene
    addiu   $a1, $zero, 3
1:  jr      $ra
    nop

# CutscenePartRead(controller, part): the first part Ready (the state a pause resumes in while paused) and a 181 waiting tried,
# the next part marked read
CutscenePartRead2:
    lw      $v0, CUTSCENE($a0)
    bne     $v0, $a1, 3f
    nop
    lw      $v0, BITS($a0)
    ori     $v0, $v0, FIRST_PART_READ
    sw      $v0, BITS($a0)
    sw      $zero, WAITED($a0)
    lw      $v1, STATE($a0)
    addiu   $v0, $zero, PAUSED
    bne     $v1, $v0, 1f
    addiu   $v0, $zero, READY
    jr      $ra
    sw      $v0, PAUSED_STATE($a0)
1:  b       CutsceneRetryStart
    sw      $v0, STATE($a0)
3:  lw      $v0, NEXT_PART($a0)
    bne     $v0, $a1, 4f
    nop
    sw      $zero, WAITED($a0)
    lw      $v0, BITS($a0)
    ori     $v0, $v0, NEXT_PART_READ
    sw      $v0, BITS($a0)
4:  jr      $ra
    nop

# DestroyCutscene(part, flags) for StopCutscene: a part being read is left to its reader
CutsceneDrop:
    lbu     $v0, READING($a0)
    bnez    $v0, 1f
    nop
    j       DestroyCutscene
    nop
1:  jr      $ra
    nop

# Keeps the executable's CRC (the XOR of its words) the retail one's: the generator works it out
    .globl CrcBalance
CrcBalance:
    .word   0

# The sites, each named by the function it's in and its offset there (hex)

    .section .site.QueueObjectMovie.0, "ax"
    j       CutsceneQueue
    nop

    .section .site.QueueMovie.0, "ax"
    j       CutsceneQueueMusic
    nop

    .section .site.StopScriptMovie.0, "ax"
    j       CutsceneCancel
    nop

    .section .site.StopCutsceneMusic.0, "ax"
    j       CutsceneStopMusic
    nop

    .section .site.UpdateReadyCutscene.0, "ax"
    j       CutsceneRetryStart
    nop

    .section .site.LoadCutscenePart.0, "ax"
    j       CutsceneLoadPart
    nop

    .section .site.CutscenePartRead.0, "ax"
    j       CutscenePartRead2
    nop

    .section .site.CutsceneReaderMissing.0, "ax"
    j       CutscenePartMissing
    nop

    # The reader's Read: ReadCutscene and CutscenePartRead only while the controller has the part
    .section .site.LoadCutscene.20, "ax"
    daddu   $a0, $s0, $zero
    jal     CutsceneReadPart
    daddu   $a1, $sp, $zero
    nop
    nop
    nop

    # StartReadCutscene: the music's check and play by the settings, no frames waited counted, never skippable
    .section .site.StartReadCutscene.24, "ax"
    jal     CutsceneMusicReady
    daddu   $a0, $s0, $zero

    .section .site.StartReadCutscene.80, "ax"
    daddu   $a0, $s0, $zero
    mtc1    $zero, $f14
    jal     CutscenePlayMusic

    .section .site.StartReadCutscene.108, "ax"
    daddu   $v0, $zero, $zero

    .section .site.StartReadCutscene.150, "ax"
    nop

    .section .site.StartReadCutscene.188, "ax"
    nop

    # StopCutscene: 0x1514 is the settings, never destroyed; the parts dropped through CutsceneDrop
    .section .site.StopCutscene.124, "ax"
    b       StopCutscene + 0x140

    .section .site.StopCutscene.14c, "ax"
    jal     CutsceneDrop

    .section .site.StopCutscene.164, "ax"
    jal     CutsceneDrop

    .section .site.StopCutscene.17c, "ax"
    jal     CutsceneDrop
