/* SDK behavior double, with real OpenThread public headers. Not a radio model. */
#include "esp_openthread.h"
#include "openthread/thread.h"
#include "openthread/udp.h"
#include "openthread/message.h"
#include "nilframework_openthread.h"
#include <string.h>
struct otInstance {int unused;};
struct otMessage {uint8_t data[600];uint16_t length,offset;int used;};
static otInstance instance;
static otMessage messages[4];
static otDeviceRole role;
static bool enabled,locked;
static otUdpSocket *opened;
static otStateChangedCallback changed;
static void *changed_context;
static int stage,fail_stage,live_messages,fault,fail_close;
static int task_id=1,isr;
static uint8_t sent[512];static int sent_length,sent_port;
static otIp6Address local={.mFields={.m8={0xfd,0,0,0,0,0,0,0,0,0,0,0,0,0,0,1}}};
static void check(otInstance *i){if(i!=&instance || !locked)fault=1;}
static bool fail(void){stage++;return stage==fail_stage;}
void *xTaskGetCurrentTaskHandle(void){return (void *)(uintptr_t)task_id;}
int xPortInIsrContext(void){return isr;}
otInstance *esp_openthread_get_instance(void){return &instance;}
bool esp_openthread_lock_acquire(unsigned ticks){(void)ticks;if(locked){fault=2;return false;}locked=true;return true;}
void esp_openthread_lock_release(void){if(!locked)fault=3;locked=false;}
otDeviceRole otThreadGetDeviceRole(otInstance *i){check(i);return role;}
bool otIp6IsEnabled(otInstance *i){check(i);return enabled;}
otError otIp6SetEnabled(otInstance *i,bool value){check(i);if(value && fail())return OT_ERROR_FAILED;enabled=value;return OT_ERROR_NONE;}
otError otThreadSetEnabled(otInstance *i,bool value){check(i);if(value && fail())return OT_ERROR_FAILED;role=value ? OT_DEVICE_ROLE_DETACHED : OT_DEVICE_ROLE_DISABLED;if(changed)changed(OT_CHANGED_THREAD_ROLE,changed_context);return OT_ERROR_NONE;}
const otIp6Address *otThreadGetMeshLocalEid(otInstance *i){check(i);return &local;}
otError otDatasetGetActiveTlvs(otInstance *i,otOperationalDatasetTlvs *t){check(i);t->mLength=2;t->mTlvs[0]=1;t->mTlvs[1]=0;return OT_ERROR_NONE;}
otError otDatasetParseTlvs(const otOperationalDatasetTlvs *t,otOperationalDataset *d){(void)d;if(fail() || t->mLength!=2 || t->mTlvs[0]!=1 || t->mTlvs[1]!=0)return OT_ERROR_PARSE;return OT_ERROR_NONE;}
otError otDatasetSetActiveTlvs(otInstance *i,const otOperationalDatasetTlvs *t){check(i);(void)t;return fail() ? OT_ERROR_FAILED : OT_ERROR_NONE;}
otError otSetStateChangedCallback(otInstance *i,otStateChangedCallback callback,void *context){check(i);if(fail())return OT_ERROR_FAILED;changed=callback;changed_context=context;return OT_ERROR_NONE;}
void otRemoveStateChangeCallback(otInstance *i,otStateChangedCallback callback,void *context){check(i);if(changed!=callback || changed_context!=context)fault=4;changed=NULL;}
otError otUdpOpen(otInstance *i,otUdpSocket *s,otUdpReceive callback,void *context){check(i);if(opened || fail())return OT_ERROR_FAILED;opened=s;s->mHandler=callback;s->mContext=context;return OT_ERROR_NONE;}
otError otUdpBind(otInstance *i,otUdpSocket *s,const otSockAddr *a,otNetifIdentifier netif){check(i);if(s!=opened || a->mPort!=61631 || netif!=OT_NETIF_THREAD_INTERNAL)fault=5;return fail() ? OT_ERROR_FAILED : OT_ERROR_NONE;}
otError otUdpClose(otInstance *i,otUdpSocket *s){check(i);if(opened!=s)fault=6;if(fail_close)return OT_ERROR_FAILED;opened=NULL;return OT_ERROR_NONE;}
otMessage *otUdpNewMessage(otInstance *i,const otMessageSettings *settings){check(i);if(settings)fault=7;if(fail())return NULL;for(int j=0;j<4;j++)if(!messages[j].used){messages[j]=(otMessage){.used=1};live_messages++;return messages+j;}return NULL;}
otError otMessageAppend(otMessage *m,const void *data,uint16_t length){if(fail())return OT_ERROR_NO_BUFS;if(!m->used || length>512)fault=8;memcpy(m->data,data,length);m->length=length;return OT_ERROR_NONE;}
void otMessageFree(otMessage *m){if(!m->used)fault=9;m->used=0;live_messages--;}
otError otUdpSend(otInstance *i,otUdpSocket *s,otMessage *m,const otMessageInfo *info){check(i);if(s!=opened || !m->used)fault=10;if(fail())return OT_ERROR_FAILED;sent_length=m->length;sent_port=info->mPeerPort;memcpy(sent,m->data,m->length);otMessageFree(m);return OT_ERROR_NONE;}
uint16_t otMessageGetOffset(const otMessage *m){return m->offset;}
uint16_t otMessageGetLength(const otMessage *m){return m->length;}
uint16_t otMessageRead(const otMessage *m,uint16_t offset,void *buffer,uint16_t length){if(offset>m->length || length>m->length-offset)return 0;memcpy(buffer,m->data+offset,length);return length;}
int hex_ot_test_role(int value){locked=true;role=(otDeviceRole)value;if(changed)changed(OT_CHANGED_THREAD_ROLE,changed_context);locked=false;return 0;}
int ot_model_receive(int length,int value){uint8_t address[16]={0xfd};address[15]=2;otMessage m={.length=(uint16_t)(length+2),.offset=2,.used=1};for(int j=0;j<length && j<598;j++)m.data[j+2]=(uint8_t)(value+j);otMessageInfo info={0};memcpy(info.mPeerAddr.mFields.m8,address,16);info.mPeerPort=12345;locked=true;if(opened)opened->mHandler(opened->mContext,&m,&info);locked=false;memset(&m,0,sizeof(m));return 0;}
int hex_ot_test_failure(int value){stage=0;fail_stage=value;return 0;}
int hex_ot_test_sent(void){return sent_length*100000+sent_port+(sent_length ? sent[0] : 0);}
int hex_ot_test_finish(void){return fault || locked || opened!=NULL || changed!=NULL || live_messages || enabled || role!=OT_DEVICE_ROLE_DISABLED;}
int hex_ot_test_wrong_owner(int value){task_id=value;return 0;}

int hex_ot_test_close_failure(int value){fail_close=value;return 0;}
