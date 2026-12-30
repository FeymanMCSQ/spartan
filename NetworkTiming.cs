using System.Text.Json;

namespace Spartan;

// Optional setup diagnostics. Only retain fixed categories, elapsed times and
// HTTP status. Never request a body, serialize a CDP packet or write URLs.
internal sealed class NetworkTiming(bool gpt)
{
    sealed class Request(string category,double start){
        public readonly string Category=category;
        public readonly double Start=start;
        public bool Received;
    }
    readonly Dictionary<string,Request> active=new();
    readonly string file=Path.Combine(Session.Root,gpt?"chat-timing.log":"gemini-timing.log");
    int lines,sequence;
    public void Note(string text){
        if(Interlocked.Increment(ref lines)>4000)return;
        try{File.AppendAllText(file,$"{DateTime.UtcNow:HH:mm:ss.fff} {text}\n");}catch(IOException){}
    }
    static string? Category(JsonElement request){
        if(!Uri.TryCreate(request.GetProperty("url").GetString(),UriKind.Absolute,out var url))return null;
        string path=url.AbsolutePath;
        bool post=request.GetProperty("method").GetString()=="POST";
        if(url.Scheme!="https")return null;
        if(url.Host.EndsWith(".google.com") && path.Contains("processSession",StringComparison.OrdinalIgnoreCase))return "session";
        if(url.Host.StartsWith("geminiweb-pa."))return "gemini-api";
        if(url.Host=="ogs.google.com")return "google-widget";
        if(url.Host=="gemini.google.com" && path=="/_/bscframe")return "internal-frame";
        if(path.Contains("StreamGenerate",StringComparison.OrdinalIgnoreCase))return "generation";
        if(url.Host=="gemini.google.com"){
            if(path.EndsWith("/batchexecute"))return "batch";
            if(path.Contains("BardChatUi"))return "chat-rpc";
            if(post)return "google-post";
        }
        if(url.Host=="chatgpt.com"){
            if(path.Contains("/conversation/prepare"))return "prepare";
            if(path.EndsWith("/conversation") && post)return "generation";
            if(path.Contains("/conversation/"))return post?"chat-post":"history";
            if(path.Contains("/sentinel/"))return "verification";
            if(post)return "chatgpt-post";
        }
        if(path.Contains("/deployments/dil/") && url.Host.EndsWith(".openai.com"))return "renderer";
        if(url.Host=="waa-pa.googleapis.com")return "google-check";
        if(url.Host.EndsWith(".googleapis.com"))return "google-api";
        if(url.Host.EndsWith(".google.com"))return "google";
        if(post)return "other-post";
        if(url.Host.EndsWith(".gstatic.com"))return "static";
        return null;
    }
    public void Observe(string method,JsonElement args){
        if(!args.TryGetProperty("requestId",out var key) || !args.TryGetProperty("timestamp",out var stamp))return;
        var id=key.GetString()!;
        double time=stamp.GetDouble();
        if(method=="Network.webSocketFrameReceived" || method=="Network.webSocketFrameSent"){
            Note(method=="Network.webSocketFrameReceived"?"socket receive":"socket send");
            return;
        }
        if(method=="Network.requestWillBeSent"){
            var raw=args.GetProperty("request");
            var category=Category(raw);
            var kind=args.TryGetProperty("type",out var t)?t.GetString():"";
            if(!gpt && kind is "Image" or "Font" or "Stylesheet" or "Script")return;
            if(category==null && args.TryGetProperty("type",out var type) &&
                type.GetString() is "XHR" or "Fetch" or "EventSource")category="other-request";
            if(category==null || active.Count>=1024)return;
            var verb=raw.GetProperty("method").GetString();
            category=$"#{++sequence} {category} {(verb is "GET" or "POST" or "OPTIONS"?verb:"other")} {kind}";
            active[id]=new Request(category,time);
            Note(category+" start");
            return;
        }
        if(!active.TryGetValue(id,out var request))return;
        var elapsed=Math.Max(0,(int)Math.Round((time-request.Start)*1000));
        string prefix=$"{request.Category} +{elapsed}ms ";
        switch(method){
            case "Network.responseReceived":
                var response=args.GetProperty("response");
                var protocol=response.TryGetProperty("protocol",out var proto)?proto.GetString():"";
                Note(prefix+"headers "+response.GetProperty("status").GetInt32()+" "+(protocol is "h2" or "h3" or "http/1.1"?protocol:"other"));
                if((elapsed>1500 || request.Category.Contains(" session ")) && response.TryGetProperty("timing",out var tm)){
                    Note(prefix+"send ended +"+tm.GetProperty("sendEnd").GetDouble()+"ms, headers began +"+tm.GetProperty("receiveHeadersStart").GetDouble()+"ms");
                }
                break;
            case "Network.dataReceived" when args.GetProperty("dataLength").GetInt32()>0:
                if(!request.Received || request.Category.Contains(" session ") || request.Category.Contains(" generation ") ||
                   (!gpt && (request.Category.EndsWith("XHR") || request.Category.EndsWith("Fetch"))))
                    Note(prefix+(request.Received?"data":"first data"));
                request.Received=true;break;
            case "Network.eventSourceMessageReceived":Note(prefix+"event");break;
            case "Network.loadingFinished":
            case "Network.loadingFailed":
                active.Remove(id);
                string? error=args.TryGetProperty("errorText",out var err)?err.GetString():null;
                Note(prefix+(method=="Network.loadingFinished"?"complete":
                    args.TryGetProperty("canceled",out var canceled) && canceled.GetBoolean()?"canceled":"failed")+
                    (error!=null && System.Text.RegularExpressions.Regex.IsMatch(error,@"^net::ERR_[A-Z_]+$")?" "+error:""));break;
        }
    }
}
