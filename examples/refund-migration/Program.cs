using System.Net;
using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Collections.Concurrent;

// Three independent, disposable copies of a €100 payment. There is no PSP or bank.
var builder=WebApplication.CreateBuilder();
builder.WebHost.ConfigureKestrel(o=>o.Listen(IPAddress.Loopback,0));
builder.Logging.ClearProviders();
builder.Services.AddValidation();
await using var server=builder.Build();
var db=new ConcurrentDictionary<string,Ledger>();
var entered=new ConcurrentDictionary<string,int>();
server.MapPost("/shadow/{version}/{test}",(string version,string test,Refund request)=>
{
    var key=version+"/"+test;
    entered.AddOrUpdate(key,1,(_,v)=>v+1);
    var ledger=db[key];
    lock(ledger)
    {
        if (request.Actor!="agent")return Results.StatusCode(403);
        if (version!="candidate" && ledger.Seen.TryGetValue(request.Key,out var previous))
            return previous==request.Cents?Results.Ok(new{receipt=request.Key}):Results.Conflict();
        if (request.Cents>10000-ledger.Refunded)return Results.UnprocessableEntity();
        ledger.Refunded+=request.Cents;
        ledger.Postings.Add(request.Cents);
        ledger.Seen[request.Key]=request.Cents;
        return Results.Ok(new{receipt=request.Key});
    }
});
await server.StartAsync();
try
{
    using var client=new HttpClient(new HttpClientHandler{UseProxy=false}){BaseAddress=new Uri(server.Urls.Single()),Timeout=TimeSpan.FromSeconds(10)};
    Refund a=new("R1",3500,"agent");
    var cases=new (string id,Refund[] input,int[] expected,int cents)[]{
        ("single",[a],[200],3500),
        ("retry",[a,a],[200,200],3500),
        ("new-key",[a,a with {Key="R2"}],[200,200],7000),
        ("zero",[a with {Cents=0}],[400],0),
        ("negative",[a with {Cents=-1}],[400],0),
        ("over-limit",[a,a with {Key="R3",Cents=6600}],[200,422],3500),
        ("wrong-role",[a with {Actor="viewer"}],[403],0),
        ("changed-amount",[a,a with {Cents=4000}],[200,409],3500),
        ("exact-limit",[a,a with {Key="R2",Cents=6500}],[200,200],10000),
        ("replay-at-limit",[a with {Cents=10000},a with {Cents=10000}],[200,200],10000)
    };
    List<object> runs=[];
    int candidateFailures=0,hidden=0;
    foreach(var (id,input,expected,cents) in cases)
    {
        List<Result> observed=[];
        foreach(var version in new[]{"current","candidate","fixed"})
        {
            var key=version+"/"+id;
            Ledger ledger=new();
            db[key]=ledger;
            List<int> statuses=[];
            List<string> bodies=[];
            foreach(var message in input)
            {
                using var response=await client.PostAsJsonAsync("/shadow/"+key,message);
                statuses.Add((int)response.StatusCode);
                bodies.Add(response.IsSuccessStatusCode?await response.Content.ReadAsStringAsync():"");
            }
            int calls=entered.GetValueOrDefault(key);
            if(calls!=input.Count(m=>m.Cents>0))throw new Exception("Validation did not intercept invalid input");
            if(ledger.Refunded!=ledger.Postings.Sum()||ledger.Refunded>10000)throw new Exception("Balance invariant");
            var result=new Result(version,statuses,bodies,calls,ledger.Postings,ledger.Refunded);
            observed.Add(result);
            if(version!="candidate" && (!statuses.SequenceEqual(expected)||ledger.Refunded!=cents))
                throw new Exception($"Unexpected {version} result for {id}");
        }
        var current=observed[0];var candidate=observed[1];var fixedCopy=observed[2];
        bool SameReply(Result r)=>current.statuses.SequenceEqual(r.statuses)&&current.receipts.SequenceEqual(r.receipts);
        bool SameMoney(Result r)=>current.postings.SequenceEqual(r.postings)&&current.totalCents==r.totalCents;
        bool statusMatch=current.statuses.SequenceEqual(candidate.statuses);
        bool match=SameReply(candidate)&&SameMoney(candidate);
        if(!SameReply(fixedCopy)||!SameMoney(fixedCopy))throw new Exception("Fixed replay differs");
        if(!match)candidateFailures++;
        if(statusMatch&&!SameMoney(candidate))hidden++;
        if(match!=(id is not ("retry" or "changed-amount" or "replay-at-limit")))throw new Exception("Unexpected comparison");
        if(id=="retry"&&(!SameReply(candidate)||candidate.totalCents!=7000||candidate.postings.Count!=2))throw new Exception("Missing counterexample");
        runs.Add(new{id,input,observed,statusMatch,sameMoney=SameMoney(candidate),match});
        Console.WriteLine($"{id,-17} {string.Join('/',current.statuses),8} vs {string.Join('/',candidate.statuses),8} | cents {current.totalCents,5} vs {candidate.totalCents,5} | {(match?"OK":"BLOCK")}");
    }
    if(candidateFailures!=3||hidden!=1)throw new Exception("Unexpected release gate");
    File.WriteAllText("payments.json",JsonSerializer.Serialize(new{runtime=Environment.Version.ToString(),scope="isolated in-memory ledgers",candidateFailures,hidden,runs},new JsonSerializerOptions{WriteIndented=true}));
    Console.WriteLine("PASS 10/10 comparisons. Candidate blocked on 3, fixed copy matches on 10. No live cutover.");
}
finally {await server.StopAsync();}
public record Refund([Required] string Key,[Range(1,10000)] int Cents,[Required] string Actor);
public record Result(string version,List<int> statuses,List<string> receipts,int handlerCalls,List<int> postings,int totalCents);
class Ledger
{
    public int Refunded {get;set;}
    public List<int> Postings {get;}=[];
    public Dictionary<string,int> Seen {get;}=[];
}
