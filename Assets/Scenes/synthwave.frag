void mainImage(out vec4 o,vec2 fc){
 vec2 uv=(fc-.5*iResolution)/iResolution.y;
 float hy=-.02;
 vec3 sky=mix(vec3(.9,.2,.55),vec3(.05,.02,.2),smoothstep(hy,.6,uv.y));
 vec3 col=sky;
 vec2 sp=uv-vec2(0.,.2);float sd=length(sp)-.26;
 float bands=step(.0,sin((uv.y-.05)*80.-iTime*.0)+ .9-(uv.y-.0)*3.5);
 vec3 sun=mix(vec3(1.,.85,.2),vec3(1.,.15,.5),clamp((.2-uv.y)*3.5+.5,0.,1.));
 col=mix(col,sun,smoothstep(.004,-.004,sd)*(uv.y>.03?bands:1.));
 col+=vec3(1.,.3,.6)*exp(-max(sd,0.)*9.)*.35;
 float m=.06*noise(vec2(uv.x*7.,1.5))+.035*noise(vec2(uv.x*17.,4.))+.01;
 col=mix(col,vec3(.03,.0,.1),smoothstep(.003,-.003,uv.y-hy-m*step(.0,uv.y-hy+.0)));
 if(uv.y<hy){
  float y=hy-uv.y;float z=.16/y;float x=uv.x*z*1.2;
  float zz=z+iTime*1.6;
  float w=.05+z*.012;
  float gl=smoothstep(w,.0,.5-abs(fract(x*.5)-.5))+smoothstep(w,.0,.5-abs(fract(zz*.5)-.5));
  vec3 floorc=mix(vec3(.12,.0,.22),vec3(.03,0.,.1),clamp(y*4.,0.,1.));
  col=floorc+vec3(1.,.25,.85)*gl*exp(-z*.035)*1.3+vec3(.9,.2,.6)*exp(-y*14.)*.35;
 }
 float st=step(.992,hash21(floor(uv*vec2(120.,70.))))*step(.12,uv.y);
 col+=st*vec3(.8,.8,1.)*.7;
 o=vec4(col,1.);
}
