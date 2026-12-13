add_library(nilframework_runtime STATIC src/heap.c src/strings.c src/exceptions.c src/handles.c src/statics.c src/unwind.c src/numeric.c src/delegates.c src/callbacks.c src/marshalling.c src/marshal_callbacks.c src/callback_queue.c)
target_include_directories(nilframework_runtime PUBLIC include)
target_compile_features(nilframework_runtime PUBLIC c_std_11)
target_compile_options(nilframework_runtime PRIVATE -ffreestanding -fno-builtin -fno-strict-aliasing)

# Optional freestanding memory functions. Platforms with libc need not link this.
add_library(nilframework_memory STATIC src/memory.c src/arm_memory.c)
target_compile_features(nilframework_memory PUBLIC c_std_11)
target_compile_options(nilframework_memory PRIVATE -ffreestanding -fno-builtin)
