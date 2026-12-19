using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using System.Text.RegularExpressions;

namespace Oakhaven.Pages;

public class AdminModel(ContentService service) : PageModel
{
    public Node Current {get;private set;} = null!;
    public Document Doc {get;private set;} = null!;
    public List<(Node Page,string Title)> Tree => service.Tree();
    public Definition Schema => Definitions.Get(Current.Type);
    public string? Error {get;private set;}
    public int Expected {get;private set;}

    public IActionResult OnGet(int id=2)
    {
        if(service.Find(id) is not Node n)return NotFound();
        Current=n;Expected=n.Draft;Doc=service.Read(n,n.Draft);
        return Page();
    }

    public IActionResult OnPostCreate(int parent,string title,string slug,string type)
    {
        if(service.Find(parent) is not Node n || !Definitions.Pages.Any(t=>t.Key==type))return BadRequest();
        if(string.IsNullOrWhiteSpace(title)||title.Length>90||!Regex.IsMatch(slug??"", "^[a-z0-9]+(-[a-z0-9]+)*$")||slug=="admin")
            return RedirectToPage(new {id=parent,notice="Enter a title and a valid URL segment."});
        var path=n.Path.TrimEnd('/')+"/"+slug;
        if(service.Tree().Any(x=>x.Page.Path==path))
            return RedirectToPage(new {id=parent,notice="That URL is already in use."});
        try{
            var id=service.Create(n,path,type,new(new(){["title"]=title.Trim()},[]));
            return RedirectToPage(new {id,notice="Draft created."});
        }catch(DbUpdateException){return ConflictResult();}
    }

    IActionResult ConflictResult()=>StatusCode(409,"The page changed. Reload the editor before trying again.");

    public IActionResult OnPost(int id,int version,string operation)
    {
        if(service.Find(id) is not Node n)return NotFound();
        Current=n;Expected=version;
        var form=Request.Form;
        string Get(string key)=>form[key].ToString().Trim();
        var fields=Schema.Fields.ToDictionary(f=>f.Key,f=>Get("field."+f.Key));
        var headings=form["heading"];
        var bodies=form["body"];
        if(headings.Count!=bodies.Count||headings.Count>50)return BadRequest();
        var blocks=Enumerable.Range(0,headings.Count).Select(i=>new TextBlock(headings[i]??"",bodies[i]??"")).ToList();
        var mode=Get("bannerMode");
        if(mode is not ("inherit" or "custom" or "hidden"))return BadRequest();
        Doc=new(fields,blocks,mode,Get("banner"));
        if(operation=="preview")return Partial("_Website",service.View(n,Doc));
        if(operation is not ("save" or "publish"))return BadRequest();
        if(operation=="publish"){
            var missing=Schema.Fields.Where(f=>f.Required&&fields[f.Key].Length==0).Select(f=>f.Group+" / "+f.Label).ToList();
            if(missing.Count>0)Error="Complete these fields before publishing — "+string.Join(", ",missing);
            else if(n.ParentId is int parent&&service.Find(parent)?.Published is null)Error="Publish the parent first.";
            else if(mode=="custom"&&Doc.Banner=="")Error="Enter the announcement or choose another layout option.";
        }
        if(Doc.Title.Length==0)Error="A page title is required.";
        if(Error!=null)return Page();
        try{
            if(!service.Save(n,version,Doc,operation=="publish"))return ConflictResult();
        }catch(DbUpdateConcurrencyException){return ConflictResult();}
        return RedirectToPage(new {id,notice=operation=="publish"?"Page published.":"Draft saved."});
    }
}
