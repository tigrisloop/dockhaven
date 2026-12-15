float H(vec2 p){float h=0.,a=.32,f=.7;vec2 d=vec2(.8,.6);
 for(int i=0;i<6;i++){h+=a*sin(dot(p,d)*f+iTime*(.6+.18*float(i)));d=vec2(d.x*.8-d.y*.6,d.x*.6+d.y*.8);f*=1.65;a*=.5;}return h;}
vec3 sky(vec3 rd){vec3 sun=normalize(vec3(.35,.16,1.));float s=max(dot(rd,sun),0.);
 vec3 c=mix(vec3(.95,.58,.36),vec3(.08,.2,.5),clamp(rd.y*2.4,0.,1.));
 c+=vec3(1.,.72,.45)*(pow(s,6.)*.3+pow(s,700.)*3.);return c;}
void mainImage(out vec4 o,vec2 fc){
 vec2 uv=(fc-.5*iResolution)/iResolution.y;
 vec3 ro=vec3(0.,1.5,iTime*.9),rd=normalize(vec3(uv.x,uv.y-.1,1.));
 vec3 col=sky(rd);
 if(rd.y<0.){
  float t=0.;
  for(int i=0;i<64;i++){vec3 p=ro+rd*t;float h=p.y-H(p.xz);if(h<.004*t)break;t+=h*.55;if(t>90.)break;}
  if(t<90.){
   vec3 p=ro+rd*t;float e=.03+.002*t;
   vec3 n=normalize(vec3(H(p.xz-vec2(e,0.))-H(p.xz+vec2(e,0.)),2.*e,H(p.xz-vec2(0.,e))-H(p.xz+vec2(0.,e))));
   float fr=pow(1.-max(dot(n,-rd),0.),4.)*.9+.04;
   vec3 base=mix(vec3(0.,.1,.16),vec3(0.,.28,.34),clamp(p.y*.6+.5,0.,1.));
   col=mix(base,sky(reflect(rd,n)),fr);
   col=mix(col,sky(vec3(rd.x,.02,rd.z)),1.-exp(-t*.018));
  }
 }
 o=vec4(col,1.);
}
