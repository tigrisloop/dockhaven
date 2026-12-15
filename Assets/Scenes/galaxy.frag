float dens(vec3 p){
 float r=length(p.xz);float a=atan(p.z,p.x);
 float arm=.5+.5*sin(a*2.-log(r+.05)*4.5+iTime*.12);
 float disc=exp(-abs(p.y)*(7.+r*5.))*exp(-r*1.15);
 float dust=noise(p.xz*5.+vec2(iTime*.02,0.));
 return disc*(.15+arm*arm*1.4)*(.5+dust)+exp(-r*5.5)*exp(-abs(p.y)*4.)*1.6;}
void mainImage(out vec4 o,vec2 fc){
 vec2 uv=(fc-.5*iResolution)/iResolution.y;
 vec3 ro=vec3(0.,1.55,-2.6);vec3 f=normalize(vec3(0.,.05,0.)-ro);
 vec3 r=normalize(cross(vec3(0.,1.,0.),f)),u=cross(f,r);
 vec3 rd=normalize(f*1.5+r*uv.x+u*uv.y);
 float ang=iTime*.03;ro.xz*=rot(ang);rd.xz*=rot(ang);
 vec3 col=vec3(.004,.006,.018);
 float st=step(.9965,hash21(floor(uv*vec2(300.,170.))));col+=st*vec3(.7,.8,1.)*.6;
 float t=1.2;vec3 acc=vec3(0.);
 for(int i=0;i<56;i++){vec3 p=ro+rd*t;float d=dens(p);
  vec3 emit=mix(vec3(.45,.55,1.),vec3(1.,.72,.45),exp(-length(p.xz)*2.2));
  acc+=emit*d*.15;t+=.085;}
 col+=acc;
 o=vec4(col,1.);
}
