// Draws the logo and every icon made from it: node design/logo.js   (writes design/app.ico, design/logo.png, design/logo.svg and ios/icons)
const fs=require('fs'),path=require('path'),zlib=require('zlib'),here=__dirname;
// drops (capsules) that melt together: smooth union, traced, then a few smooth curves through the outline
const cap=(p,[ax,ay,bx,by,ra,rb])=>{const dx=bx-ax,dy=by-ay,l=dx*dx+dy*dy;const t=l?Math.max(0,Math.min(1,((p[0]-ax)*dx+(p[1]-ay)*dy)/l)):0;return Math.hypot(p[0]-ax-t*dx,p[1]-ay-t*dy)-(ra+((rb||ra)-ra)*t)};
const smin=(a,b,k)=>{const h=Math.max(k-Math.abs(a-b),0)/k;return Math.min(a,b)-h*h*h*k/6};
function trace(caps,k){const f=p=>caps.map(c=>cap(p,c)).reduce((a,b)=>smin(a,b,k));const N=280,g=[];for(let y=0;y<=N;y++){g[y]=[];for(let x=0;x<=N;x++)g[y][x]=f([x-12,y-12])}
 const seg=new Map();const key=p=>p[0].toFixed(3)+','+p[1].toFixed(3);const it=(x1,y1,x2,y2)=>{const a=g[y1][x1],b=g[y2][x2],t=a/(a-b);return[x1+(x2-x1)*t-12,y1+(y2-y1)*t-12]};
 const add=(a,b)=>{for(const[q,r]of[[a,b],[b,a]]){const m=key(q);if(!seg.has(m))seg.set(m,{p:q,n:[]});seg.get(m).n.push(key(r))}};
 for(let y=0;y<N;y++)for(let x=0;x<N;x++){const e=[];const s=(a,b)=>(a<0)!==(b<0);if(s(g[y][x],g[y][x+1]))e.push(it(x,y,x+1,y));if(s(g[y][x+1],g[y+1][x+1]))e.push(it(x+1,y,x+1,y+1));if(s(g[y+1][x],g[y+1][x+1]))e.push(it(x,y+1,x+1,y+1));if(s(g[y][x],g[y+1][x]))e.push(it(x,y,x,y+1));if(e.length>=2)add(e[0],e[1]);if(e.length==4)add(e[2],e[3])}
 const out=[],seen=new Set();for(const[m]of seg){if(seen.has(m))continue;const loop=[];let c=m;while(c&&!seen.has(c)){seen.add(c);const v=seg.get(c);loop.push(v.p);c=v.n.find(z=>!seen.has(z))}if(loop.length>20)out.push(loop)}return out}
function curve(loop,step){let L=0;const n=loop.length,d=[0];for(let i=1;i<=n;i++){L+=Math.hypot(loop[i%n][0]-loop[i-1][0],loop[i%n][1]-loop[i-1][1]);d.push(L)}const m=Math.max(8,Math.round(L/step));const at=s=>{s=((s%L)+L)%L;let i=1;while(d[i]<s)i++;const t=(s-d[i-1])/(d[i]-d[i-1]||1),a=loop[i-1],b=loop[i%n];return[a[0]+(b[0]-a[0])*t,a[1]+(b[1]-a[1])*t]};
 const p=[],t=[];for(let i=0;i<m;i++){const s=i*L/m,a=at(s-2),b=at(s+2),h=Math.hypot(b[0]-a[0],b[1]-a[1]);p.push(at(s));t.push([(b[0]-a[0])/h,(b[1]-a[1])/h])}const q=L/m/3;const f=v=>+v.toFixed(1);
 let o=`M${f(p[0][0])} ${f(p[0][1])}`;for(let i=0;i<m;i++){const j=(i+1)%m;o+=`C${f(p[i][0]+t[i][0]*q)} ${f(p[i][1]+t[i][1]*q)} ${f(p[j][0]-t[j][0]*q)} ${f(p[j][1]-t[j][1]*q)} ${f(p[j][0])} ${f(p[j][1])}`}return o+'Z'}
function make(caps,k,step=17){let l=trace(caps,k);const a=l.flat(),x=a.map(p=>p[0]),y=a.map(p=>p[1]);const x0=Math.min(...x),x1=Math.max(...x),y0=Math.min(...y),y1=Math.max(...y),s=224/Math.max(x1-x0,y1-y0);l=l.map(q=>q.map(p=>[128+(p[0]-(x0+x1)/2)*s,128+(p[1]-(y0+y1)/2)*s]));return l.map(q=>curve(q,step)).join('')}
const Shape=[[[176,58,150,122,43,27],[46,130,124,134,36,25],[150,142,178,188,27,47]],74];
const Back=.035;      // the black behind it
/// The logo in white on black, N x N, three numbers a pixel. size: its width in 256. flat: without the light, for tiny sizes.
function draw(N,size,flat,flatFile){
 let l=trace(...Shape)[0];
 {// even steps, then the outline is relaxed so no join shows
  const n=l.length,d=[0];for(let i=1;i<=n;i++)d.push(d[i-1]+Math.hypot(l[i%n][0]-l[i-1][0],l[i%n][1]-l[i-1][1]));const M=720,L=d[n],e=[];for(let i=0,j=1;i<M;i++){const s=i*L/M;while(d[j]<s)j++;const t=(s-d[j-1])/(d[j]-d[j-1]||1),a=l[j-1],b=l[j%n];e.push([a[0]+(b[0]-a[0])*t,a[1]+(b[1]-a[1])*t])}
  const sg=8.5*M/L,r=Math.ceil(sg*3);l=e.map((_,i)=>{let x=0,y=0,z=0;for(let k=-r;k<=r;k++){const w=Math.exp(-k*k/2/sg/sg),p=e[(i+k+M)%M];x+=p[0]*w;y+=p[1]*w;z+=w}return[x/z,y/z]})}const X=l.map(p=>p[0]),Y=l.map(p=>p[1]),x0=Math.min(...X),x1=Math.max(...X),y0=Math.min(...Y),y1=Math.max(...Y),k=size/Math.max(x1-x0,y1-y0);
 // centred by weight and by box, half each
 let ar=0,mx=0,my=0;l.forEach((p,i)=>{const q=l[(i+1)%l.length],c=p[0]*q[1]-q[0]*p[1];ar+=c;mx+=(p[0]+q[0])*c;my+=(p[1]+q[1])*c});mx/=3*ar;my/=3*ar;const cx=((x0+x1)/2+mx)/2,cy=((y0+y1)/2+my)/2;
 l=l.map(p=>[128+(p[0]-cx)*k,128+(p[1]-cy)*k]);if(flatFile)fs.writeFileSync(flatFile,`<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 256 256" width="256" height="256" role="img"><title>Gloop</title><rect width="256" height="256" rx="58"/><path fill="#fff" d="${curve(l,15)}"/></svg>\n`);
 l=l.filter((p,i)=>i%2==0);const n=l.length,u=256/N,D=new Float32Array(N*N);
 for(let y=0;y<N;y++){const py=(y+.5)*u;for(let x=0;x<N;x++){const px=(x+.5)*u;let b=1e9,ins=false;for(let i=0,j=n-1;i<n;j=i++){const A=l[j],B=l[i],ex=B[0]-A[0],ey=B[1]-A[1],wx=px-A[0],wy=py-A[1],t=Math.max(0,Math.min(1,(wx*ex+wy*ey)/(ex*ex+ey*ey||1))),qx=wx-ex*t,qy=wy-ey*t,q=qx*qx+qy*qy;if(q<b)b=q;if((A[1]>py)!==(B[1]>py)&&px<A[0]+ex*(py-A[1])/ey)ins=!ins}D[y*N+x]=ins?Math.sqrt(b):-Math.sqrt(b)}}
 const W=27;let H=D.map(v=>{const t=Math.max(0,Math.min(1,v/W));return W*.95*Math.sqrt(1-(1-t)*(1-t))});
 const blur=(a,sig)=>{const r=Math.ceil(sig*3),g=[];let z=0;for(let i=-r;i<=r;i++)z+=g[i+r]=Math.exp(-i*i/2/sig/sig);const p=(a,sx,sy)=>{const o=new Float32Array(N*N);for(let y=0;y<N;y++)for(let x=0;x<N;x++){let v=0;for(let i=-r;i<=r;i++){const xx=Math.max(0,Math.min(N-1,x+i*sx)),yy=Math.max(0,Math.min(N-1,y+i*sy));v+=a[yy*N+xx]*g[i+r]}o[y*N+x]=v/z}return o};return p(p(a,1,0),0,1)};
 H=blur(H,1.5/u);const ss=(a,b,v)=>{v=Math.max(0,Math.min(1,(v-a)/(b-a)));return v*v*(3-2*v)};const out=new Float32Array(N*N*3).fill(Back);
 if(flat){for(let i=0;i<N*N;i++){const c=Back+(.98-Back)*Math.max(0,Math.min(1,D[i]/u+.5));out[i*3]=out[i*3+1]=out[i*3+2]=c}return out}
 for(let y=1;y<N-1;y++)for(let x=1;x<N-1;x++){const i=y*N+x,dd=D[i];if(dd<-u)continue;const gx=-(H[i+1]-H[i-1])/2/u,gy=-(H[i+N]-H[i-N])/2/u,m=Math.hypot(gx,gy,1),nx=gx/m,ny=gy/m,nz=1/m;const rx=2*nz*nx,ry=2*nz*ny,rz=2*nz*nz-1;
  const gl=Math.hypot(nx,ny)||1,al=(nx*-.55+ny*-.835)/gl,away=Math.max(0,nx*.55+ny*.835);
  // white liquid: the light from above left burns out to pure white, the far side and the inside of the edge take on the black around it
  const key=ss(.72,.985,rx*-.50+ry*-.68+rz*.535), back=ss(.70,1,rx*.55+ry*.75+rz*.36);
  const line=Math.exp(-Math.pow((dd-2.6)/1.5,2))*(.35+.65*Math.pow(Math.abs(al),1.4));
  const dark=.26*Math.exp(-Math.pow((dd-8.5)/4.6,2))*(.3+.7*Math.max(0,-al)) + .30*Math.pow(away,1.5)*ss(3,10,dd) + .035*ss(60,215,y*u)*ss(8,34,dd);
  let c=.945-dark;c+=(1-c)*Math.min(1,key*1.0+back*.6*ss(4,10,dd)+line*.95);c=Math.max(0,Math.min(1,c));
  const a=Math.max(0,Math.min(1,dd/u+.5));const tint=[c*.985+.015*c*c,c*.993+.007*c*c,c];for(let q=0;q<3;q++)out[i*3+q]=Back*(1-a)+a*Math.min(1,tint[q])}
 return out}
/// Averages areas, so any size stays clean. round: black tile with see-through corners.
function shrink(px,N,S,round){const o=Buffer.alloc(S*S*4),k=N/S;for(let y=0;y<S;y++)for(let x=0;x<S;x++){const v=[0,0,0];let a=0,n=0;const y0=y*k,y1=y0+k,x0=x*k,x1=x0+k;
  for(let j=Math.floor(y0);j<Math.min(N,Math.ceil(y1));j++)for(let i=Math.floor(x0);i<Math.min(N,Math.ceil(x1));i++){const w=(Math.min(j+1,y1)-Math.max(j,y0))*(Math.min(i+1,x1)-Math.max(i,x0));let q=1;
   if(round){const h=N/2,m=N*.03,r=N*.23,dx=Math.max(0,Math.abs(i+.5-h)-(h-m-r)),dy=Math.max(0,Math.abs(j+.5-h)-(h-m-r));q=Math.max(0,Math.min(1,r-Math.hypot(dx,dy)+.5))}
   n+=w;a+=w*q;for(let c=0;c<3;c++)v[c]+=w*q*px[(j*N+i)*3+c]}
  const i=(y*S+x)*4;for(let c=0;c<3;c++)o[i+c]=Math.round(255*(a?v[c]/a:0));o[i+3]=Math.round(255*a/n)}return o}
function png(S,rgba,opaque){const b=opaque?3:4,raw=Buffer.alloc(S*(S*b+1));for(let y=0;y<S;y++)for(let x=0;x<S;x++)rgba.copy(raw,y*(S*b+1)+1+x*b,(y*S+x)*4,(y*S+x)*4+b);
 const crc=d=>{let c=~0;for(const v of d){c^=v;for(let i=0;i<8;i++)c=c>>>1^(c&1?0xEDB88320:0)}return~c>>>0},ch=(t,d)=>{const q=Buffer.concat([Buffer.from(t),d]),o=Buffer.alloc(q.length+8);o.writeUInt32BE(d.length);q.copy(o,4);o.writeUInt32BE(crc(q),q.length+4);return o};
 const h=Buffer.alloc(13);h.writeUInt32BE(S);h.writeUInt32BE(S,4);h[8]=8;h[9]=opaque?2:6;return Buffer.concat([Buffer.from([137,80,78,71,13,10,26,10]),ch('IHDR',h),ch('IDAT',zlib.deflateSync(raw,{level:9})),ch('IEND',Buffer.alloc(0))])}
const big=draw(1024,182,false,path.join(here,'logo.svg')),tile=draw(1024,196,false),small=draw(1024,214,true);
fs.writeFileSync(path.join(here,'logo.png'),png(1024,shrink(big,1024,1024),true));
const ico=[256,64,48,40,32,24,20,16].map(s=>[s,png(s,shrink(s<=32?small:tile,1024,s,true))]),head=Buffer.alloc(6+16*ico.length);head.writeUInt16LE(1,2);head.writeUInt16LE(ico.length,4);let at=head.length;
ico.forEach(([s,d],i)=>{const e=6+16*i;head[e]=head[e+1]=s&255;head.writeUInt16LE(1,e+4);head.writeUInt16LE(32,e+6);head.writeUInt32LE(d.length,e+8);head.writeUInt32LE(at,e+12);at+=d.length});fs.writeFileSync(path.join(here,'app.ico'),Buffer.concat([head,...ico.map(x=>x[1])]));
const phone=path.join(here,'..','ios','icons');fs.mkdirSync(phone,{recursive:true});for(const[n,s]of[['Icon60@2x',120],['Icon60@3x',180],['Icon40@2x',80],['Icon40@3x',120],['Icon29@2x',58],['Icon29@3x',87]])fs.writeFileSync(path.join(phone,n+'.png'),png(s,shrink(tile,1024,s),true));
