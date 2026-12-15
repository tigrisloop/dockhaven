float cd(vec3 p){
 float n=noise3(p*vec3(.5,.9,.5)+vec3(iTime*.1,0.,iTime*.04))*.6+noise3(p*vec3(1.1,1.8,1.1))*.3+noise3(p*vec3(2.6,3.,2.6))*.12;
 float band=smoothstep(-1.9,-.7,p.y)*smoothstep(.25,-.5,p.y);
 return max(n*band*2.6-.85,0.);}
void mainImage(out vec4 o,vec2 fc){
 vec2 uv=(fc-.5*iResolution)/iResolution.y;
 vec3 ro=vec3(0.,1.0,iTime*.6),rd=normalize(vec3(uv.x,uv.y-.2,1.));
 vec3 sunDir=normalize(vec3(.3,.12,.9));
 float sg=max(dot(rd,sunDir),0.);
 vec3 sky=mix(vec3(1.,.62,.4),vec3(.12,.25,.6),clamp(rd.y*3.+.25,0.,1.));
 sky+=vec3(1.,.75,.45)*(pow(sg,10.)*.5+pow(sg,400.)*2.);
 vec3 col=sky;float T=1.;vec3 acc=vec3(0.);
 float t=.4+hash21(fc+iTime)*.2;
 for(int i=0;i<60;i++){
  vec3 p=ro+rd*t;
  float d=cd(p);
  if(d>.002){
   float dl=cd(p+sunDir*.4);
   float lit=clamp((d-dl)*3.5+.5,0.,1.);
   vec3 c=mix(vec3(.38,.34,.5),vec3(1.,.82,.62),lit);
   float a=clamp(d*1.2,0.,1.);
   acc+=T*a*c;T*=1.-a;if(T<.03)break;}
  t+=.15+t*.035;if(t>48.)break;}
 float fog=1.-exp(-t*.02);
 col=col*T+acc;
 o=vec4(col,1.);
}
