using System.Net;
using System.Text.Json;
using Microsoft.Data.Sqlite;

string DbFile = @"C:\item-app\items.db";
string SchemaFile = @"C:\item-app\schema.sql";

// open a connection to the sqlite db
SqliteConnection OpenDb()
{
    var conn = new SqliteConnection($"Data Source={DbFile}");
    conn.Open();
    return conn;
}

// helper to write json back to the response
async Task WriteJsonAsync(HttpListenerResponse resp, object data)
{
    resp.ContentType = "application/json";
    var buf = JsonSerializer.SerializeToUtf8Bytes(data);
    resp.ContentLength64 = buf.Length;
    await resp.OutputStream.WriteAsync(buf);
    resp.OutputStream.Close();
}

// init db from schema if it doesnt exist yet
if (!File.Exists(DbFile))
{
    var sql = File.ReadAllText(SchemaFile);
    using var conn = OpenDb();
    using var cmd = conn.CreateCommand();
    cmd.CommandText = sql;
    cmd.ExecuteNonQuery();
    Console.WriteLine("db created from schema.sql");
}

async Task GetItemsAsync(HttpListenerResponse resp)
{
    var items = new List<object>();
    using var conn = OpenDb();
    using var cmd = conn.CreateCommand();
    cmd.CommandText = "SELECT Id, Name FROM Items ORDER BY Id;";
    using var rdr = cmd.ExecuteReader();
    while (rdr.Read())
    {
        items.Add(new { id = rdr.GetInt32(0), name = rdr.GetString(1) });
    }
    await WriteJsonAsync(resp, items);
}

async Task PostItemAsync(HttpListenerRequest req, HttpListenerResponse resp)
{
    using var sr = new StreamReader(req.InputStream, req.ContentEncoding);
    var body = await sr.ReadToEndAsync();
    using var doc = JsonDocument.Parse(body);
    var name = doc.RootElement.GetProperty("name").GetString();
    if (name == null) throw new Exception("name is required");

    using var conn = OpenDb();
    using var cmd = conn.CreateCommand();
    cmd.CommandText = "INSERT INTO Items (Name) VALUES ($name) RETURNING Id, Name;";
    cmd.Parameters.AddWithValue("$name", name);
    using var rdr = cmd.ExecuteReader();
    rdr.Read();
    var newItem = new { id = rdr.GetInt32(0), name = rdr.GetString(1) };
    resp.StatusCode = 201;
    await WriteJsonAsync(resp, newItem);
}

async Task GetExternalAsync(HttpListenerResponse resp)
{
    // call the joke api and return setup + punchline
    var http = new HttpClient();
    var json = await http.GetStringAsync("https://official-joke-api.appspot.com/random_joke");
    using var doc = JsonDocument.Parse(json);
    var root = doc.RootElement;
    var joke = new
    {
        setup = root.GetProperty("setup").GetString(),
        punchline = root.GetProperty("punchline").GetString()
    };
    await WriteJsonAsync(resp, joke);
}

async Task HandleAsync(HttpListenerContext ctx)
{
    var req = ctx.Request;
    var resp = ctx.Response;

    // cors headers so the frontend can call this
    resp.Headers.Add("Access-Control-Allow-Origin", "*");
    resp.Headers.Add("Access-Control-Allow-Methods", "GET, POST, OPTIONS");
    resp.Headers.Add("Access-Control-Allow-Headers", "Content-Type");

    if (req.HttpMethod == "OPTIONS")
    {
        resp.StatusCode = 204;
        resp.Close();
        return;
    }

    var path = req.Url?.AbsolutePath ?? "/";
    try
    {
        if (path == "/items" && req.HttpMethod == "GET")
        {
            await GetItemsAsync(resp);
        }
        else if (path == "/items" && req.HttpMethod == "POST")
        {
            await PostItemAsync(req, resp);
        }
        else if (path == "/external" && req.HttpMethod == "GET")
        {
            await GetExternalAsync(resp);
        }
        else
        {
            resp.StatusCode = 404;
            await WriteJsonAsync(resp, new { error = "not found" });
        }
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine(ex.Message);
        resp.StatusCode = 500;
        await WriteJsonAsync(resp, new { error = ex.Message });
    }
}

var listener = new HttpListener();
listener.Prefixes.Add("http://localhost:3000/");
listener.Start();
Console.WriteLine("listening on http://localhost:3000");

while (true)
{
    var ctx = await listener.GetContextAsync();
    _ = HandleAsync(ctx);
}
