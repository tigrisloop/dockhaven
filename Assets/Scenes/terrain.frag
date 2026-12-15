float T(vec2 p){float h=0.,a=.9;for(int i=0;i<4;i++){h+=a*noise(p);p=p*2.1+vec2(11.,5.);a*=.46;}return h;}
float Tn(vec2 p){float h=0.,a=.9;for(int i=0;i<6;i++){h+=a*noise(p);p=p*2.1+vec2(11.,5.);a*=.46;}return h;}
vec3 sky(vec3 rd){vec3 sun=normalize(vec3(-.4,.12,1.));float s=max(dot(rd,sun),0.);
 vec3 c=mix(vec3(1.,.5,.3),vec3(.18,.2,.45),clamp(rd.y*1.8,0.,1.));
 c+=vec3(1.,.6,.3)*(pow(s,10.)*.5+pow(s,400.)*2.);return c;}
void mainImage(out vec4 o,vec2 fc){
 vec2 uv=(fc-.5*iResolution)/iResolution.y;
 float z=iTime*.35;
 vec3 ro=vec3(sin(iTime*.05)*1.5,0.,z);ro.y=T(ro.xz*.5)*2.6+1.2;
 vec3 rd=normalize(vec3(uv.x,uv.y-.12,1.));
 vec3 col=sky(rd);
 float t=.2;bool hit=false;
 for(int i=0;i<90;i++){vec3 p=ro+rd*t;float h=p.y-T(p.xz*.5)*2.6;if(h<.003*t){hit=true;break;}t+=h*.5;if(t>70.)break;}
 if(hit){
  vec3 p=ro+rd*t;vec2 q=p.xz*.5;float e=.02;
  vec3 n=normalize(vec3(Tn(q-vec2(e,0.))-Tn(q+vec2(e,0.)),e*1.6,Tn(q-vec2(0.,e))-Tn(q+vec2(0.,e))));
  float h=T(q)*2.6;
  vec3 rock=mix(vec3(.16,.1,.14),vec3(.5,.28,.22),smoothstep(.0,2.2,h));
  rock=mix(rock,vec3(.95,.85,.85),smoothstep(3.0,3.9,h+n.y));
  vec3 L=normalize(vec3(-.4,.2,1.));
  col=rock*(.12+max(dot(n,L),0.)*vec3(1.,.62,.4)*1.3);
  col=mix(col,sky(vec3(rd.x,.03,rd.z)),1.-exp(-t*.035));
 }
 o=vec4(col,1.);
}
