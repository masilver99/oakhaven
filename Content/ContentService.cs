using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace Oakhaven;

public class ContentService(SiteDb db)
{
    public Node? Find(int id) => db.Nodes.Find(id);
    public Document Read(Node n, int version) => db.Revisions.Find(n.Id,version)!.Read();
    public List<(Node Page, string Title)> Tree() =>
        (from n in db.Nodes join r in db.Revisions on new { NodeId=n.Id, Number=n.Draft } equals new { r.NodeId, r.Number }
         orderby n.Path select new { n,r }).ToList().Select(x => (x.n,x.r.Read().Title)).ToList();

    public SiteView? Public(string path)
    {
        var n = db.Nodes.SingleOrDefault(n => n.Path == path);
        return n?.Published is int v ? View(n,Read(n,v)) : null;
    }

    public SiteView View(Node n, Document content)
    {
        var banner = content;
        var parent = n.ParentId;
        while (banner.BannerMode == "inherit" && parent is int id)
        {
            var ancestor = Find(id)!;
            if (ancestor.Published is not int live) break;
            banner = Read(ancestor,live);
            parent = ancestor.ParentId;
        }
        var links = (from node in db.Nodes join r in db.Revisions on new { NodeId=node.Id, Number=node.Published }
                     equals new { r.NodeId, Number=(int?)r.Number }
                     where node.ParentId == null || db.Nodes.Any(root => root.ParentId == null && root.Id == node.ParentId)
                     orderby node.Id select new {node.Path,r}).ToList().Select(x => (x.Path,x.r.Read().Title)).ToList();
        return new(n.Type,content,banner.BannerMode=="custom" ? banner.Banner : "",links);
    }

    public int Create(Node parent,string path,string type,Document content)
    {
        using var tx = db.Database.BeginTransaction();
        var node=Insert(parent,path,type,content,false);
        tx.Commit();
        return node.Id;
    }

    Node Insert(Node? parent,string path,string type,Document content,bool publish)
    {
        var n = new Node {ParentId=parent?.Id,Path=path,Type=type};
        db.Add(n);
        db.SaveChanges();
        Append(n,content,publish);
        return n;
    }

    public bool Save(Node n,int expected,Document content,bool publish)
    {
        if (expected!=n.Draft) return false;
        using var tx = db.Database.BeginTransaction();
        db.Entry(n).Reload();
        if (expected!=n.Draft) return false;
        Append(n,content,publish);
        tx.Commit();
        return true;
    }

    void Append(Node n,Document content,bool publish)
    {
        n.Draft++;
        if(publish)n.Published=n.Draft;
        db.Revisions.Add(new Revision { NodeId=n.Id, Number=n.Draft, Payload=JsonSerializer.Serialize(content) });
        db.SaveChanges();
    }

    public void Seed()
    {
        using var tx=db.Database.BeginTransaction();
        if(db.Nodes.Any())return;
        var home=Insert(null,"/","standard",new(new() {["title"]="Home"},[new("Welcome to Portside","Follow the team from the waterfront. Check Fixtures for our next match.")],"custom","Season passes are now available at the club office."),true);
        var fixture=Insert(home,"/fixtures","fixture",new(new(){
            ["title"]="Fixtures",["opponent"]="Bay City SC",["stadium"]="Harbor Park",["date"]="2027-03-13",
            ["kickoff"]="15:00",["admission"]="$18 adults · $8 children",["parking"]="Use the north lot off Pier Street.",
            ["sale"]="Box office opens at noon.",["description"]="Plan your next match day at Harbor Park."
        },[new("Getting here","The stadium is a short walk from the ferry terminal.")]),true);
        Insert(fixture,"/fixtures/visiting","standard",new(new(){["title"]="Visiting supporters"},[new("Away section","Enter at Gate B. Accessible seating is available at the front of the stand.")]),true);
        tx.Commit();
    }
}
