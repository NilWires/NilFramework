#ifndef HA_RUNTIME_INTERNAL_H
#define HA_RUNTIME_INTERNAL_H
#include "nilframework_runtime.h"
static inline void *ha_sequence_data_internal(HaSequence *sequence) { return (unsigned char *)sequence+sequence->header.type->object_bytes; }
HaSequence *ha_sequence_new_internal(HaContext *, const HaType *, int32_t length);
HaSequence *ha_literal_find_internal(HaContext *, const uint16_t *, int32_t length);
void ha_exception_context_init(HaContext *);
int ha_object_owned_internal(HaContext *, HaObject *);
extern const HaType ha_string_type;
#endif
