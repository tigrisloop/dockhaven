void mainImage(out vec4 o,vec2 fc){
 vec2 uv=(fc-.5*iResolution)/iResolution.y;float t=iTime*.06;
 vec3 col=mix(vec3(.01,.02,.05),vec3(.0,.05,.09),smoothstep(-.5,.6,uv.y));
 vec2 g=uv*70.;float h=hash21(floor(g));
 col+=step(.986,h)*smoothstep(.45,.0,length(fract(g)-.5))*(.5+.5*sin(iTime*2.+h*60.))*vec3(.8,.9,1.)*smoothstep(-.1,.3,uv.y);
 for(int i=0;i<4;i++){float f=float(i);
  float depth=1.+f*.55;
  float x=uv.x*depth+t*(1.5+f);
  float base=.12+.07*f+.14*fbm(vec2(x*.9,t*2.+f*5.))+.05*sin(x*2.+f);
  float streak=.55+.45*noise(vec2(x*18.,t*6.+f));
  float band=exp(-pow((uv.y-base)*(5.5-f*.6),2.))*smoothstep(-.35,.1,uv.y-base+.2);
  float curtain=smoothstep(base-.45,base+.05,uv.y)*smoothstep(base+.7,base,uv.y);
  vec3 c=mix(vec3(.1,1.,.5),vec3(.6,.2,.95),smoothstep(base,base+.5,uv.y)+.15*f);
  col+=c*(band*.9+curtain*.35*streak)*streak*(.55-.08*f);}
 float rim=smoothstep(-.3,-.5,uv.y);
 col=mix(col,vec3(.0,.01,.02),rim);
 float sil=.1*noise(vec2(uv.x*3.,.5))+.06*noise(vec2(uv.x*9.,2.))-.34;
 col=mix(col,vec3(.0,.005,.01),smoothstep(.004,-.004,uv.y-sil));
 o=vec4(col,1.);
}
