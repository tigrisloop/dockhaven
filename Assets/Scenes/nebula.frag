void mainImage(out vec4 o,vec2 fc){
 vec2 uv=(fc-.5*iResolution)/iResolution.y;float t=iTime*.03;
 vec3 col=vec3(.01,.008,.03);
 for(int l=0;l<3;l++){float f=float(l);float s=1.2+f*.9;
  vec2 p=uv*s+vec2(t*(1.+f*.6),-t*.4*(1.+f))+f*13.;
  vec2 q=vec2(fbm(p+vec2(0.,t*3.)),fbm(p+vec2(5.2,1.3)-t*2.));
  float n=fbm(p+3.*q);
  vec3 c=pal(n*.8+f*.22+t*.4,vec3(.5,.35,.6),vec3(.5,.4,.4),vec3(1.,1.,.8),vec3(.0,.25,.55));
  col+=c*smoothstep(.38,.85,n)*(.5-.12*f)*.8;}
 for(int l=0;l<3;l++){float f=float(l);vec2 g=uv*(40.+f*35.)+f*7.+vec2(t*(8.+f*5.),0.);
  float h=hash21(floor(g));float m=step(.975,h);
  float tw=.6+.4*sin(iTime*(1.5+h*3.)+h*40.);
  col+=m*smoothstep(.45,.0,length(fract(g)-.5))*tw*vec3(.8,.9,1.)*(.8-.2*f);}
 col*=1.15-.5*dot(uv,uv);
 o=vec4(col,1.);
}
