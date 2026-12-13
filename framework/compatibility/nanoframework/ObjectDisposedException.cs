namespace System {
    public class ObjectDisposedException : InvalidOperationException {
        public string? ObjectName {get;}
        public ObjectDisposedException():this(null){}
        public ObjectDisposedException(string? objectName):base("Cannot access a disposed object."){ObjectName=objectName;}
    }
}
