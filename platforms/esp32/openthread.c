/* ESP-IDF OpenThread native-radio adapter. A single application task owns the
 * public API; stack callbacks are serialized by the OpenThread API lock. */
#include "nilframework_openthread.h"
#include "sdkconfig.h"
#if !CONFIG_IDF_TARGET_ESP32C6 || !CONFIG_OPENTHREAD_ENABLED
#error This profile requires ESP32-C6 with native OpenThread enabled
#endif
#include "esp_openthread.h"
#include "esp_openthread_lock.h"
#include "openthread/ip6.h"
#include "openthread/thread.h"
#include "openthread/udp.h"
#include "openthread/message.h"
#include "freertos/FreeRTOS.h"
#include "freertos/task.h"
#include <string.h>
static TaskHandle_t owner;
static otUdpSocket socket;
static int opened,registered,active;
static HexOtRole notify_role;
static HexOtReceive notify_receive;
static int failure(otError e){return e==OT_ERROR_NONE ? 0 : -1000-(int)e;}
static int enter(void) {
    if(xPortInIsrContext() || (owner && owner!=xTaskGetCurrentTaskHandle()))return -5;
    if(!esp_openthread_get_instance())return -4;
    return esp_openthread_lock_acquire(pdMS_TO_TICKS(1000)) ? 0 : -7;
}
static void state_changed(otChangedFlags flags,void *context) {
    (void)context;if((flags&OT_CHANGED_THREAD_ROLE) && notify_role)notify_role((int)otThreadGetDeviceRole(esp_openthread_get_instance()));
}
static void receive(void *context,otMessage *message,const otMessageInfo *info) {
    (void)context;
    uint16_t offset=otMessageGetOffset(message),total=otMessageGetLength(message);
    if(!notify_receive)return;
    if(total<offset || total-offset>HEX_OT_MAX_DATAGRAM){notify_receive(info->mPeerAddr.mFields.m8,info->mPeerPort,NULL,HEX_OT_MAX_DATAGRAM+1);return;}
    uint8_t data[HEX_OT_MAX_DATAGRAM];int length=total-offset;
    if(otMessageRead(message,offset,data,(uint16_t)length)!=length){notify_receive(info->mPeerAddr.mFields.m8,info->mPeerPort,NULL,HEX_OT_MAX_DATAGRAM+1);return;}
    notify_receive(info->mPeerAddr.mFields.m8,info->mPeerPort,data,length);
}
/* Called under the stack lock. On a cleanup failure, retain ownership and
 * resources so Close can retry; never reset socket storage while it is linked. */
static int stop_locked(otInstance *instance) {
    otError e=otThreadSetEnabled(instance,false);if(e)return failure(e);
    e=otIp6SetEnabled(instance,false);if(e)return failure(e);
    if(opened){e=otUdpClose(instance,&socket);if(e)return failure(e);opened=0;}
    if(registered){otRemoveStateChangeCallback(instance,state_changed,NULL);registered=0;}
    notify_role=NULL;notify_receive=NULL;active=0;owner=NULL;return 0;
}
int hx_ot_start(const uint8_t *dataset,int length,int port,HexOtRole role,HexOtReceive rx) {
    if(active)return -3;
    int error=enter();if(error)return error;
    if(opened || registered){int cleanup=stop_locked(esp_openthread_get_instance());if(cleanup){esp_openthread_lock_release();return cleanup;}}
    owner=xTaskGetCurrentTaskHandle();otInstance *instance=esp_openthread_get_instance();
    if(otThreadGetDeviceRole(instance)!=OT_DEVICE_ROLE_DISABLED || otIp6IsEnabled(instance)){owner=NULL;esp_openthread_lock_release();return -3;}
    memset(&socket,0,sizeof(socket));otOperationalDatasetTlvs tlvs={0};
    if(length){tlvs.mLength=(uint8_t)length;memcpy(tlvs.mTlvs,dataset,(size_t)length);}
    else {otError e=otDatasetGetActiveTlvs(instance,&tlvs);if(e){owner=NULL;esp_openthread_lock_release();return failure(e);}}
    otOperationalDataset decoded;
    otError e=otDatasetParseTlvs(&tlvs,&decoded);
    if(!e)e=otUdpOpen(instance,&socket,receive,NULL);
    if(!e){opened=1;otSockAddr local={0};local.mPort=(uint16_t)port;e=otUdpBind(instance,&socket,&local,OT_NETIF_THREAD_INTERNAL);}
    if(!e)e=otDatasetSetActiveTlvs(instance,&tlvs);
    if(!e){e=otSetStateChangedCallback(instance,state_changed,NULL);if(!e)registered=1;}
    if(!e){notify_role=role;notify_receive=rx;e=otIp6SetEnabled(instance,true);}
    if(!e)e=otThreadSetEnabled(instance,true);
    if(e) {
        error=failure(e);int cleanup=stop_locked(instance);
        notify_role=NULL;notify_receive=NULL;
        if(registered){otRemoveStateChangeCallback(instance,state_changed,NULL);registered=0;}
        // Valid OpenThread close/disable APIs are idempotent here; a port failure
        // is reported distinctly and blocks another start until native recovery.
        esp_openthread_lock_release();return cleanup ? -11 : error;
    }
    active=1;esp_openthread_lock_release();return 0;
}
int hx_ot_stop(void) {int e=enter();if(e)return e;int result=stop_locked(esp_openthread_get_instance());esp_openthread_lock_release();return result;}
int hx_ot_role(void){int e=enter();if(e)return e;int role=(int)otThreadGetDeviceRole(esp_openthread_get_instance());esp_openthread_lock_release();return role;}
int hx_ot_address(uint8_t *address) {
    int e=enter();if(e)return e;const otIp6Address *a=otThreadGetMeshLocalEid(esp_openthread_get_instance());
    if(a)memcpy(address,a->mFields.m8,16);esp_openthread_lock_release();return a ? 0 : -4;
}
int hx_ot_send(const uint8_t *address,int port,const uint8_t *data,int length) {
    int error=enter();if(error)return error;
    otInstance *instance=esp_openthread_get_instance();otMessage *message=otUdpNewMessage(instance,NULL);
    if(!message){esp_openthread_lock_release();return -9;}
    otError e=otMessageAppend(message,data,(uint16_t)length);otMessageInfo info={0};
    memcpy(info.mPeerAddr.mFields.m8,address,16);info.mPeerPort=(uint16_t)port;
    if(!e)e=otUdpSend(instance,&socket,message,&info);
    if(e)otMessageFree(message); // Success transfers ownership to OpenThread.
    esp_openthread_lock_release();return failure(e);
}
