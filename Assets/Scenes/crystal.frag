float oct(vec3 p,float s){p=abs(p);return (p.x+p.y+p.z-s)*.57735027;}
float smin(float a,float b,float k){float h=max(k-abs(a-b),0.)/k;return min(a,b)-h*h*k*.25;}
float map(vec3 p){
 vec3 q=p;q.xz*=rot(iTime*.25);q.xy*=rot(iTime*.17);
 float d=oct(q,1.05);
 vec3 r=p;r.yz*=rot(iTime*.3);r.xz*=rot(-iTime*.2);
 d=smin(d,oct(r*1.0,.85),.25);
 d=max(d,-(length(p)-.55));
 vec3 s=p-vec3(1.9,.3,.4);s.xy*=rot(iTime*.4);d=min(d,oct(s,.38));
 vec3 u=p+vec3(1.8,.5,-.3);u.yz*=rot(-iTime*.35);d=min(d,oct(u,.3));
 return d;}
vec3 nrm(vec3 p){vec2 e=vec2(.002,0.);return normalize(vec3(map(p+e.xyy)-map(p-e.xyy),map(p+e.yxy)-map(p-e.yxy),map(p+e.yyx)-map(p-e.yyx)));}
void mainImage(out vec4 o,vec2 fc){
 vec2 uv=(fc-.5*iResolution)/iResolution.y;
 vec3 ro=vec3(0.,0.,-4.),rd=normalize(vec3(uv,1.4));
 vec3 col=mix(vec3(.01,.03,.07),vec3(.03,.07,.14),smoothstep(-.6,.7,uv.y))*(1.1-.6*dot(uv,uv));
 float t=0.;
 for(int i=0;i<72;i++){float d=map(ro+rd*t);if(d<.002){
   vec3 p=ro+rd*t,n=nrm(p);float fr=pow(1.-max(dot(n,-rd),0.),2.5);
   vec3 c=pal(dot(n,vec3(.4,.7,.3))+.35*dot(rd,n)+iTime*.04,vec3(.5),vec3(.5),vec3(1.),vec3(.0,.1,.2));
   vec3 L=normalize(vec3(-.5,.7,-.6));
   col=c*(.25+.6*max(dot(n,L),0.))+fr*vec3(.5,.8,1.)*.7+pow(max(dot(reflect(rd,n),L),0.),60.);break;}
  t+=d;if(t>10.)break;}
 o=vec4(col,1.);
}
