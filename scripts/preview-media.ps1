# SPDX-License-Identifier: MPL-2.0
#requires -Version 7.2
# Render local Markdown, collect approved images only, and make a portable offline review.
[CmdletBinding()]
param()
$ErrorActionPreference='Stop'
Push-Location (Split-Path -Parent $PSScriptRoot)
try{
    & ./scripts/check-source.ps1
    $folder=Join-Path $pwd 'artifacts/media'
    $null=New-Item -ItemType Directory -Force -Path $folder
    $inputs=@(Get-Content -LiteralPath 'scripts/source-files.txt')
    $images=@($inputs | Where-Object {$_ -match '^docs/images/[^/]+\.(png|gif)$' -or $_ -eq 'src/Desktop/Graphite.png'})
    $pages=@('README.md','README.en.md','CONTRIBUTING.md','SECURITY.md','CHANGELOG.md')+
        @($inputs | Where-Object {$_ -match '^docs/[^/]+\.md$'})
    $views=[ordered]@{}
    $links=0
    foreach($item in $pages){
        $parent=Split-Path -Parent $item
        $html=(ConvertFrom-Markdown -Path $item).Html
        if($html -match '(?i)<(script|iframe|form|object|embed|style|link)\b| on[a-z]+='){throw "Unexpected markup in $item"}
        $html=[regex]::Replace($html,'(href|src)="([^"]+)"',{
            param($m)
            $attr=$m.Groups[1].Value
            $target=$m.Groups[2].Value
            if($target -match '^https://'){
                if($attr -ne 'href'){throw "Remote media: $target"}
                return $m.Value+' rel="noreferrer noopener" target="_blank"'
            }
            if($target.StartsWith('#')){return $m.Value}
            $relative=[Uri]::UnescapeDataString($target.Split('#')[0])
            $name=[IO.Path]::GetRelativePath($pwd.Path,[IO.Path]::GetFullPath([IO.Path]::Combine($parent,$relative),$pwd.Path)).Replace('\','/')
            if($inputs -cnotcontains $name){throw "Broken reference in $item to $name"}
            if($attr -eq 'src'){
                if($images -cnotcontains $name){throw "Unapproved image $name"}
                return "data-asset=""$name"""
            }
            if($images -ccontains $name){return "href=""#image/$name"""}
            if($pages -cnotcontains $name -and $name -notin @('LICENSE','compatibility.json')){throw "Missing page for $name"}
            return "href=""#$name"""
        })
        $links+=[regex]::Matches($html,'(href="#|data-asset=")').Count
        $views[$item]=$html
    }
    foreach($doc in 'LICENSE','compatibility.json'){$views[$doc]='<pre>'+[Net.WebUtility]::HtmlEncode((Get-Content -Raw -LiteralPath $doc))+'</pre>'}
    $data=[ordered]@{}
    foreach($item in $images){
        $ext=[IO.Path]::GetExtension($item).TrimStart('.')
        $data[$item]="data:image/$ext;base64,"+[Convert]::ToBase64String([IO.File]::ReadAllBytes((Join-Path $pwd $item)))
    }
    $markup=@'
<!doctype html>
<html lang="zh-CN"><head><meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1">
<meta http-equiv="Content-Security-Policy" content="default-src 'none'; img-src data:; style-src 'unsafe-inline'; script-src 'unsafe-inline'; base-uri 'none'; form-action 'none'">
<title>对话文件助手 · Chat File Finder · 本地预览</title>
<style>
*{box-sizing:border-box}body{margin:0;color:#eee;background:#111;font:16px/1.7 'Segoe UI','Microsoft YaHei UI',sans-serif}
body.light{background:#eee;color:#202020}nav{background:#171717;display:flex;gap:8px;align-items:center;padding:13px max(14px,calc((100% - 1000px)/2));flex-wrap:wrap;border-bottom:1px solid #3b3b3b}
nav a,button{padding:6px 10px;background:#2c2c2c;cursor:pointer;border-radius:7px;border:1px solid #404040;font:inherit;font-size:14px;line-height:1.35;color:#eee;text-decoration:none}
nav a:hover,button:hover{border-color:#ddd}nav a[aria-current="page"]{background:white;color:#171717}
nav span{margin-right:auto;font-family:Consolas,monospace;font-size:12px;color:#bcbcbc;letter-spacing:1px}
article{max-width:1000px;margin:22px auto 50px;padding:25px 36px 44px;background:#171717;border:1px solid #383838;border-radius:12px;overflow-wrap:anywhere}
.light article{background:white;border-color:#ccc}h1,h2,h3{line-height:1.32;font-weight:600;margin:1.25em 0 .5em}h1,h2{border-bottom:1px solid #8885;padding-bottom:9px}h1{margin-top:0;font-size:32px}h1 img{vertical-align:-8px}h2{font-size:23px}img{max-width:100%;height:auto;vertical-align:middle}article p>img{border-radius:9px}article a{color:inherit;text-underline-offset:4px}article a:hover{background:#8883}p,ol,ul{margin:0 0 16px}li{margin:6px 0}code,pre{font:14px/1.65 Consolas,monospace;background:#8882;border-radius:6px}code{padding:3px 6px}pre{padding:15px;white-space:pre-wrap;overflow:auto}pre code{background:none;padding:0}
table{border-collapse:collapse;margin:10px 0 20px;display:block;overflow:auto}td,th{border:1px solid #8886;padding:8px 12px;text-align:left}tr:nth-child(even){background:#8881}
.pair{display:grid;grid-template-columns:1fr 1fr;gap:18px}figure{margin:0;min-width:0}figcaption{font-size:13px;margin:9px 0 21px}button:focus-visible,a:focus-visible{outline:2px solid currentColor;outline-offset:3px}
@media(max-width:730px){article{margin:0;border-radius:0;border:none;padding:20px 16px;font-size:15px}h1{font-size:27px}h2{font-size:20px}nav span{width:100%}.pair{grid-template-columns:1fr}td,th{min-width:6.5em}}
</style>
</head><body>
<nav aria-label="Preview"><span>对话文件助手 · Chat File Finder / OFFLINE</span>
<a href="#README.md">中文</a><a href="#README.en.md">English</a><a href="#art">宣传图 / Artwork</a><a href="#docs/MEDIA.md">文案 / Copy</a>
<button id="motion" type="button"></button><button id="theme" type="button">明暗 / Theme</button></nav>
<article id="page"></article>
<script>
const pages=__PAGES__,images=__IMAGES__;
const page=document.getElementById('page'),motion=document.getElementById('motion');
let reduced=matchMedia('(prefers-reduced-motion: reduce)').matches;
function figure(name,caption){
 const key='docs/images/'+name+'.png';
 return '<figure><a href="#image/'+key+'"><img data-asset="'+key+'" alt="'+caption+'"></a><figcaption>'+caption+'</figcaption></figure>';
}
function render(){
 const key=location.hash.slice(1)||'README.md';
 document.documentElement.lang=key==='README.en.md'?'en':'zh-CN';
 if(key==='art'){
  page.innerHTML='<h1>Chat File Finder</h1><p>点击单张查看原图 · Select an image for its full size.</p><div class="pair">'+
  figure('social','分享封面 · 1280 × 640')+figure('social-en','Social preview · 1280 × 640')+
  figure('poster','竖版海报 · 1080 × 1440')+figure('poster-en','Community poster · 1080 × 1440')+'</div>';
 }else if(key.startsWith('image/') && Object.hasOwn(images,key.slice(6))){
  page.replaceChildren();
  const back=document.createElement('button');back.innerText='← 返回 / Back';back.onclick=()=>history.length>1?history.back():location.hash='README.md';page.append(back);
  const img=document.createElement('img');img.style='display:block;margin-top:20px';img.dataset.asset=key.slice(6);img.alt=img.dataset.asset;page.append(img);
 }else{page.innerHTML=Object.hasOwn(pages,key)?pages[key]:pages['README.md'];}
 for(const img of page.querySelectorAll('img[data-asset]')){
   const src=img.dataset.asset;
   img.src=images[reduced?src.replace(/tour(-en)?\.gif$/,'files$1.png'):src];
 }
 motion.textContent=reduced?'播放动图 / Play':'静态图 / Still';
 for(const a of document.querySelectorAll('nav a'))a.setAttribute('aria-current',a.hash==='#'+key?'page':'false');
 window.scrollTo(0,0);
}
motion.onclick=()=>{reduced=!reduced;render()};
document.getElementById('theme').onclick=()=>document.body.classList.toggle('light');
window.addEventListener('hashchange',render);render();
</script></body></html>
'@
    $markup=$markup.Replace('__PAGES__',($views | ConvertTo-Json -Compress -EscapeHandling EscapeHtml)).Replace('__IMAGES__',($data | ConvertTo-Json -Compress))
    $markup | Set-Content -LiteralPath "$folder/index.html" -Encoding utf8NoBOM
    $zipPath=Join-Path $folder 'chat-file-finder-media-kit.zip'
    $temp=$zipPath+'.tmp-'+[guid]::NewGuid().ToString('N')
    $zip=[IO.Compression.ZipFile]::Open($temp,[IO.Compression.ZipArchiveMode]::Create)
    try{
        foreach($path in $images+$pages+@('LICENSE','compatibility.json')){
            [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,(Join-Path $pwd $path),$path)
        }
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,"$folder/index.html",'index.html')
    }finally{$zip.Dispose()}
    [IO.File]::Move($temp,$zipPath,$true)
    Write-Output "PASS $($images.Count) approved image assets, $links internal links, preview and media ZIP"
}finally{Pop-Location}
