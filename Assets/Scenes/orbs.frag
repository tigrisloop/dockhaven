float smin(float a,float b,float k){float h=max(k-abs(a-b),0.)/k;return min(a,b)-h*h*k*.25;}
float map(vec3 p){
 float d=1e3;float t=iTime*.5;
 for(int i=0;i<6;i++){float f=float(i);
  vec3 c=vec3(sin(t*(.7+f*.13)+f*2.1)*1.5,cos(t*(.5+f*.11)+f*1.3)*.9,sin(t*(.4+f*.17)+f)*1.0);
  d=smin(d,length(p-c)-(.5+.12*sin(f*3.+t)),.9);}
 return d;}
vec3 nrm(vec3 p){vec2 e=vec2(.002,0.);return normalize(vec3(map(p+e.xyy)-map(p-e.xyy),map(p+e.yxy)-map(p-e.yxy),map(p+e.yyx)-map(p-e.yyx)));}
void mainImage(out vec4 o,vec2 fc){
 vec2 uv=(fc-.5*iResolution)/iResolution.y;
 vec3 ro=vec3(0.,0.,-4.2),rd=normalize(vec3(uv,1.5));
 vec3 bg=mix(vec3(.02,.01,.06),vec3(.07,.02,.12),smoothstep(-.6,.6,uv.y))*(1.-.5*dot(uv,uv));
 vec3 col=bg;float t=0.,glow=0.;bool hit=false;
 for(int i=0;i<64;i++){float d=map(ro+rd*t);glow+=.012/(.04+d*d*6.);if(d<.002){
   vec3 p=ro+rd*t,n=nrm(p);float fr=pow(1.-max(dot(n,-rd),0.),3.);
   vec3 base=pal(p.y*.25+p.x*.12+iTime*.03,vec3(.5),vec3(.5),vec3(1.),vec3(.0,.33,.67));
   vec3 L=normalize(vec3(.5,.8,-.6));
   hit=true;col=base*(.18+.75*max(dot(n,L),0.))+fr*vec3(.7,.5,1.)+pow(max(dot(reflect(rd,n),L),0.),40.)*.8;break;}
  t+=d;if(t>9.)break;}
 if(!hit)col+=glow*vec3(.35,.18,.7)*.55;
 o=vec4(col,1.);
}
